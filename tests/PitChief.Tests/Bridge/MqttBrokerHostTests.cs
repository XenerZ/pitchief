using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using PitChief.Bridge.Mqtt;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

public sealed class MqttBrokerHostTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static async Task<IMqttClient> ConnectAsync(int port)
    {
        var client = new MqttClientFactory().CreateMqttClient();
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer("127.0.0.1", port)
            .WithClientId("test-" + Guid.NewGuid().ToString("N"))
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .Build();
        using var cts = new CancellationTokenSource(Timeout);
        await client.ConnectAsync(options, cts.Token);
        return client;
    }

    private static int FreeLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }

    [Fact]
    public async Task Receives_messages_published_by_client()
    {
        var clock = new FakeClock();
        await using var broker = new MqttBrokerHost(clock);
        var tcs = new TaskCompletionSource<MqttInbound>(TaskCreationOptions.RunContinuationsAsynchronously);
        broker.MessageReceived += m => tcs.TrySetResult(m);
        await broker.StartAsync(FreeLoopbackPort(), CancellationToken.None);

        using var client = await ConnectAsync(broker.Port);
        const string topic = "crewchief/pitchief/1/Assetto Corsa (64 bit)/monza:/car/Race";
        await client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(Encoding.UTF8.GetBytes("{\"a\":1}"))
            .Build(), new CancellationTokenSource(Timeout).Token);

        var got = await tcs.Task.WaitAsync(Timeout);
        Assert.Equal(topic, got.Topic);
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString(got.Payload.Span));
        Assert.Equal(clock.UtcNow, got.ReceivedAt);
    }

    [Fact]
    public async Task Uses_free_port_when_preferred_is_busy()
    {
        var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        try
        {
            var busy = ((IPEndPoint)blocker.LocalEndpoint).Port;
            await using var broker = new MqttBrokerHost(new FakeClock());
            var tcs = new TaskCompletionSource<MqttInbound>(TaskCreationOptions.RunContinuationsAsynchronously);
            broker.MessageReceived += m => tcs.TrySetResult(m);

            await broker.StartAsync(busy, CancellationToken.None);

            Assert.NotEqual(busy, broker.Port);
            Assert.True(broker.IsRunning);

            using var client = await ConnectAsync(broker.Port);
            await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("t").WithPayload("x"u8.ToArray()).Build(),
                new CancellationTokenSource(Timeout).Token);
            await tcs.Task.WaitAsync(Timeout);
        }
        finally { blocker.Stop(); }
    }

    [Fact]
    public async Task Listens_on_loopback_only()
    {
        await using var broker = new MqttBrokerHost(new FakeClock());
        await broker.StartAsync(FreeLoopbackPort(), CancellationToken.None);

        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Where(e => e.Port == broker.Port).ToList();

        Assert.NotEmpty(listeners);
        Assert.Contains(listeners, e => e.Address.Equals(IPAddress.Loopback));
        // MQTTnet also opens an IPv6 endpoint by default; it must be ::1, never the wildcard address.
        Assert.All(listeners, e => Assert.True(IPAddress.IsLoopback(e.Address), $"non-loopback listener {e}"));
    }

    [Fact]
    public async Task PublishAsync_reaches_subscribed_client()
    {
        await using var broker = new MqttBrokerHost(new FakeClock());
        var injected = 0;
        broker.MessageReceived += _ => Interlocked.Increment(ref injected);
        await broker.StartAsync(FreeLoopbackPort(), CancellationToken.None);

        using var client = await ConnectAsync(broker.Port);
        var tcs = new TaskCompletionSource<MqttApplicationMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.ApplicationMessageReceivedAsync += e =>
        {
            tcs.TrySetResult(e.ApplicationMessage);
            return Task.CompletedTask;
        };
        await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
            .WithTopicFilter("/coach/pitchief", MqttQualityOfServiceLevel.AtMostOnce).Build(),
            new CancellationTokenSource(Timeout).Token);

        await broker.PublishAsync("/coach/pitchief", "{\"message\":\"Box\"}", CancellationToken.None);

        var msg = await tcs.Task.WaitAsync(Timeout);
        Assert.Equal("/coach/pitchief", msg.Topic);
        Assert.Equal("{\"message\":\"Box\"}", Encoding.UTF8.GetString(msg.Payload));
        Assert.Equal(0, Volatile.Read(ref injected));
    }

    [Fact]
    public async Task Handler_exception_does_not_break_broker()
    {
        await using var broker = new MqttBrokerHost(new FakeClock());
        var tcs = new TaskCompletionSource<MqttInbound>(TaskCreationOptions.RunContinuationsAsynchronously);
        broker.MessageReceived += _ => throw new InvalidOperationException("bad subscriber");
        broker.MessageReceived += m => tcs.TrySetResult(m);
        await broker.StartAsync(FreeLoopbackPort(), CancellationToken.None);

        using var client = await ConnectAsync(broker.Port);
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("t").WithPayload("x"u8.ToArray()).Build(),
            new CancellationTokenSource(Timeout).Token);

        await tcs.Task.WaitAsync(Timeout);
        Assert.True(client.IsConnected);
    }

    [Fact]
    public async Task Lifecycle_guards_and_idempotent_dispose()
    {
        var broker = new MqttBrokerHost(new FakeClock());
        Assert.False(broker.IsRunning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => broker.PublishAsync("t", "p", CancellationToken.None));

        await broker.StartAsync(FreeLoopbackPort(), CancellationToken.None);
        Assert.True(broker.IsRunning);
        await Assert.ThrowsAsync<InvalidOperationException>(() => broker.StartAsync(FreeLoopbackPort(), CancellationToken.None));

        await broker.DisposeAsync();
        Assert.False(broker.IsRunning);
        await broker.DisposeAsync();
    }
}
