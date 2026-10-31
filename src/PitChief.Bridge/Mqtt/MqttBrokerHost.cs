using System.Buffers;
using System.Net;
using System.Net.Sockets;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;
using PitChief.Core;

namespace PitChief.Bridge.Mqtt;

/// <summary>
/// Embedded MQTT broker bound to 127.0.0.1 only (no TLS, empty credentials accepted).
/// CrewChief publishes telemetry to it and subscribes to <c>/coach/&lt;driver&gt;</c>.
/// </summary>
public sealed class MqttBrokerHost(IClock clock) : IAsyncDisposable
{
    // Sender id stamped on messages PitChief injects, so they are not reported as client traffic.
    private const string InjectedSenderId = "pitchief-internal";

    private readonly object _gate = new();
    private MqttServer? _server;
    private bool _started;
    private bool _disposed;
    private int _port;

    public int Port => Volatile.Read(ref _port);

    public bool IsRunning => Volatile.Read(ref _server) is { IsStarted: true };

    /// <summary>
    /// Raised synchronously for every message published by a client. Handlers must be cheap;
    /// an exception thrown by one handler is swallowed and does not affect the others.
    /// </summary>
    public event Action<MqttInbound>? MessageReceived;

    public async Task StartAsync(int preferredPort, CancellationToken ct)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                throw new InvalidOperationException("The MQTT broker has already been started.");
            _started = true;
        }

        try
        {
            if (preferredPort > 0 && IsLoopbackPortFree(preferredPort))
            {
                try
                {
                    await StartOnAsync(preferredPort, ct).ConfigureAwait(false);
                    return;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Lost a race for the port; fall through to a free one.
                }
            }

            await StartOnAsync(FindFreeLoopbackPort(), ct).ConfigureAwait(false);
        }
        catch
        {
            lock (_gate) _started = false;
            throw;
        }
    }

    public async Task PublishAsync(string topic, string payload, CancellationToken ct)
    {
        var server = Volatile.Read(ref _server);
        if (server is not { IsStarted: true })
            throw new InvalidOperationException("The MQTT broker is not running.");

        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
            .WithRetainFlag(false)
            .Build();

        await server.InjectApplicationMessage(
            new InjectedMqttApplicationMessage(message) { SenderClientId = InjectedSenderId }, ct)
            .ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        MqttServer? server;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            server = _server;
            _server = null;
        }

        if (server is null) return;
        try
        {
            if (server.IsStarted)
                await server.StopAsync().ConfigureAwait(false);
        }
        finally
        {
            server.Dispose();
        }
    }

    private async Task StartOnAsync(int port, CancellationToken ct)
    {
        var factory = new MqttServerFactory();
        var options = factory.CreateServerOptionsBuilder()
            .WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback)
            // 127.0.0.1 only: IPAddress.None disables the default IPv6 listener (MQTTnet skips a None-bound family), so a
            // failing ::1 bind can never fail the start and the IPv4-only free-port probe stays correct.
            .WithDefaultEndpointBoundIPV6Address(IPAddress.None)
            .WithDefaultEndpointPort(port)
            .Build();

        var server = factory.CreateMqttServer(options);
        server.InterceptingPublishAsync += OnInterceptingPublish;

        try
        {
            await server.StartAsync().ConfigureAwait(false);
        }
        catch
        {
            server.Dispose();
            throw;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                // Disposed while starting: do not leak the listener.
                _ = server.StopAsync().ContinueWith(_ => server.Dispose(), TaskScheduler.Default);
                throw new ObjectDisposedException(nameof(MqttBrokerHost));
            }
            Volatile.Write(ref _port, port);
            Volatile.Write(ref _server, server);
        }
    }

    private Task OnInterceptingPublish(InterceptingPublishEventArgs e)
    {
        if (e.ClientId == InjectedSenderId)
            return Task.CompletedTask;

        var handlers = MessageReceived;
        if (handlers is null)
            return Task.CompletedTask;

        var inbound = new MqttInbound(
            e.ApplicationMessage.Topic,
            e.ApplicationMessage.Payload.ToArray(),
            clock.UtcNow);

        foreach (var handler in handlers.GetInvocationList().Cast<Action<MqttInbound>>())
        {
            try
            {
                handler(inbound);
            }
            catch
            {
                // A faulty subscriber must not break the broker.
            }
        }

        return Task.CompletedTask;
    }

    private static bool IsLoopbackPortFree(int port)
    {
        try
        {
            var probe = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            probe.Start();
            probe.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static int FindFreeLoopbackPort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try
        {
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        finally
        {
            probe.Stop();
        }
    }
}
