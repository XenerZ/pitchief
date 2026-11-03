using System.Text;
using PitChief.Bridge.Spotter;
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
    public async Task Waits_for_game_data_while_crewchief_runs_and_simhub_has_none_then_clears()
    {
        _ctx.SimHub.State = PitChief.Core.Race.SimSourceState.NoGame;   // SimHub answers, the game is in its menu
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

        _ctx.SimHub.State = PitChief.Core.Race.SimSourceState.Live;
        monitor.Poll();

        Assert.False(monitor.Current.WaitingForTelemetry);
    }

    [Fact]
    public void Never_waits_for_game_data_without_a_running_bridge()
    {
        Running(); // bridge never started, as after a failed start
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
    public async Task Does_not_say_waiting_while_simhub_is_down()
    {
        // Review 2 m6: "waiting, normal in the menu" next to "start SimHub" contradicts it; waiting is only for NoGame.
        Running();
        await _ctx.StartBridgeAsync(Snapshot(2, 10));
        _ctx.SimHub.State = PitChief.Core.Race.SimSourceState.Unavailable;
        _ctx.Monitor.Poll();
        Assert.False(_ctx.Monitor.Current.WaitingForTelemetry);

        _ctx.SimHub.State = PitChief.Core.Race.SimSourceState.NoGame;
        _ctx.Monitor.Poll();
        Assert.True(_ctx.Monitor.Current.WaitingForTelemetry);
    }

    [Fact]
    public async Task Reports_the_bridge_once_started()
    {
        var monitor = _ctx.Monitor;
        monitor.Poll();
        Assert.False(monitor.Current.BridgeRunning);

        await _ctx.Bridge.StartAsync(CancellationToken.None);
        monitor.Poll();

        Assert.True(monitor.Current.BridgeRunning);
        Assert.Null(monitor.Current.BridgeError);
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
