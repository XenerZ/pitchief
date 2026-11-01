using System.Text;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.SharedMemory;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.UI;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class DiagnosticsMonitorTests : IDisposable
{
    private static readonly LaunchRequest LmuSpike = new("LMU", "PitChief-Spike");

    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static CrewChiefSharedSnapshot Snapshot(int status, long ticks, params SharedPhrase[] phrases)
        => new(status, 40, ticks, 0, phrases, false);

    private void Feed(CrewChiefSharedSnapshot? snapshot)
    {
        _ctx.Bridge.Service.OnSharedMemory(snapshot);
        _ctx.Bridge.Service.ProcessPending();
    }

    private void Running()
    {
        _ctx.Supervisor.Status = new SupervisorStatus(SupervisorState.Running, LmuSpike, null, []);
        _ctx.Activate();
    }

    [Fact]
    public async Task Waits_for_telemetry_when_game_connected_and_no_mqtt_since_crewchief_started_then_clears_on_first_message()
    {
        Running();
        await _ctx.StartBridgeAsync(Snapshot(2, 10));
        var monitor = _ctx.Monitor;
        var changes = 0;
        monitor.Changed += () => changes++;

        monitor.Poll();
        for (var i = 0; i < 16; i++)
        {
            _ctx.Clock.Advance(DiagnosticsMonitor.PollInterval);
            monitor.Poll();
        }

        Assert.True(monitor.Current.WaitingForTelemetry);
        Assert.Equal(17, changes);

        _ctx.Bridge.Service.OnMqtt(new MqttInbound("crewchief/x", Encoding.UTF8.GetBytes("{}"), _ctx.Clock.UtcNow));
        monitor.Poll();

        Assert.False(monitor.Current.WaitingForTelemetry);
    }

    [Fact]
    public void Never_waits_for_telemetry_without_a_broker()
    {
        Running(); // bridge never started, as after a failed broker start
        var monitor = _ctx.Monitor;

        Feed(Snapshot(2, 10));
        for (var i = 0; i <= 20; i++)
        {
            monitor.Poll();
            _ctx.Clock.Advance(DiagnosticsMonitor.PollInterval);
        }

        Assert.False(monitor.Current.WaitingForTelemetry);
    }

    [Fact]
    public void Reports_heartbeat_from_the_latest_shared_memory_read()
    {
        Running();
        var monitor = _ctx.Monitor;

        Feed(Snapshot(1, 0));
        monitor.Poll();
        Assert.True(monitor.Current.CrewChiefOnline);
        Assert.Equal(1, monitor.Current.SharedMemory!.UpdateStatus);
        Assert.False(monitor.Current.HeartbeatMoving);

        Feed(Snapshot(2, 25));
        monitor.Poll();
        Assert.True(monitor.Current.HeartbeatMoving);

        // Region gone: offline, even though RaceState still holds the last snapshot.
        Feed(null);
        monitor.Poll();
        Assert.False(monitor.Current.CrewChiefOnline);
        Assert.False(monitor.Current.HeartbeatMoving);
        Assert.NotNull(_ctx.Bridge.Service.Current.CrewChief);
    }

    [Fact]
    public void Keeps_the_newest_50_radio_entries_newest_first()
    {
        var monitor = _ctx.Monitor;
        var start = new DateTimeOffset(2026, 10, 30, 12, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 60; i++)
            Feed(Snapshot(2, i, new SharedPhrase(0, start.AddSeconds(i), "Jim", $"phrase {i}", PhraseVoice.Chief)));
        monitor.Poll();

        var radio = monitor.Current.Radio;
        Assert.Equal(DiagnosticsMonitor.RadioEntryLimit, radio.Count);
        Assert.Equal("phrase 59", radio[0].Text);
        Assert.Equal("phrase 10", radio[^1].Text);
    }

    [Fact]
    public async Task Reports_broker_port_once_started()
    {
        _ctx.SaveSettings(new AppSettings { BrokerPort = 0 });
        var monitor = _ctx.Monitor;
        monitor.Poll();
        Assert.False(monitor.Current.BrokerRunning);

        await _ctx.Bridge.StartAsync(CancellationToken.None);
        monitor.Poll();

        Assert.True(monitor.Current.BrokerRunning);
        Assert.True(monitor.Current.BrokerPort > 0);
        Assert.Null(monitor.Current.BrokerError);
    }

    [Fact]
    public void Reading_carries_the_telemetry_store_state()
    {
        var monitor = _ctx.Monitor;
        monitor.Poll();
        Assert.Equal(PitChief.Telemetry.Storage.TelemetryStoreProblem.None, monitor.Current.TelemetryStore);

        _ctx.TelemetryStore.Problem = PitChief.Telemetry.Storage.TelemetryStoreProblem.WriteFailed;
        monitor.Poll();

        Assert.Equal(PitChief.Telemetry.Storage.TelemetryStoreProblem.WriteFailed, monitor.Current.TelemetryStore);
    }
}
