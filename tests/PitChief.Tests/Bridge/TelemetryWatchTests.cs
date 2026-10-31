using PitChief.Bridge.Diagnostics;
using PitChief.Bridge.SharedMemory;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

public sealed class TelemetryWatchTests
{
    private static readonly CrewChiefSharedSnapshot Connected = Snapshot(2);
    private static readonly CrewChiefSharedSnapshot NoGame = Snapshot(1);

    private readonly FakeClock _clock = new();

    private static CrewChiefSharedSnapshot Snapshot(int status) => new(status, 40, 100, 0, [], false);

    /// <summary>Calls Update once per second for <paramref name="seconds"/> seconds (like the UI's poll).</summary>
    private void Run(TelemetryWatch watch, int seconds, bool running, CrewChiefSharedSnapshot? shm, long total)
    {
        for (var i = 0; i < seconds; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            watch.Update(running, shm, total);
        }
    }

    [Fact]
    public void Warns_after_15s_without_mqtt_while_game_connected()
    {
        var watch = new TelemetryWatch(_clock);

        watch.Update(true, Connected, 0);
        Run(watch, 15, true, Connected, 0);
        Assert.False(watch.NoTelemetryWarning); // exactly 15 s: not yet

        Run(watch, 1, true, Connected, 0);
        Assert.True(watch.NoTelemetryWarning);
    }

    [Fact]
    public void No_warning_when_crewchief_not_running_or_game_not_connected()
    {
        var notRunning = new TelemetryWatch(_clock);
        notRunning.Update(false, Connected, 0);
        Run(notRunning, 30, false, Connected, 0);
        Assert.False(notRunning.NoTelemetryWarning);

        var noGame = new TelemetryWatch(_clock);
        noGame.Update(true, NoGame, 0);
        Run(noGame, 30, true, NoGame, 0);
        Assert.False(noGame.NoTelemetryWarning);

        var noRegion = new TelemetryWatch(_clock);
        noRegion.Update(true, null, 0);
        Run(noRegion, 30, true, null, 0);
        Assert.False(noRegion.NoTelemetryWarning);
    }

    [Fact]
    public void Warning_clears_when_telemetry_resumes()
    {
        var watch = new TelemetryWatch(_clock);
        watch.Update(true, Connected, 0);
        Run(watch, 16, true, Connected, 0);
        Assert.True(watch.NoTelemetryWarning);

        Run(watch, 1, true, Connected, 1);
        Assert.False(watch.NoTelemetryWarning);

        // M0/E5: status 2 persists after the game closes and MQTT goes quiet - that must not warn.
        Run(watch, 60, true, Connected, 1);
        Assert.False(watch.NoTelemetryWarning);
    }

    [Fact]
    public void Messages_before_crewchief_started_do_not_count()
    {
        var watch = new TelemetryWatch(_clock);
        watch.Update(false, null, 40);

        watch.Update(true, Connected, 50); // baseline taken here
        Run(watch, 16, true, Connected, 50);

        Assert.True(watch.NoTelemetryWarning);
    }

    [Fact]
    public void Warning_clears_when_crewchief_stops_or_status_leaves_2_and_timer_restarts()
    {
        var watch = new TelemetryWatch(_clock);
        watch.Update(true, Connected, 0);
        Run(watch, 16, true, Connected, 0);
        Assert.True(watch.NoTelemetryWarning);

        Run(watch, 1, true, NoGame, 0);
        Assert.False(watch.NoTelemetryWarning);

        // Back to 2: the 15 s start again.
        Run(watch, 10, true, Connected, 0);
        Assert.False(watch.NoTelemetryWarning);
        Run(watch, 7, true, Connected, 0); // first status-2 read + 16 s
        Assert.True(watch.NoTelemetryWarning);

        Run(watch, 1, false, Connected, 0);
        Assert.False(watch.NoTelemetryWarning);
    }

    [Fact]
    public void Restarted_crewchief_takes_a_new_baseline()
    {
        var watch = new TelemetryWatch(_clock);
        watch.Update(true, Connected, 0);
        Run(watch, 5, true, Connected, 120); // telemetry flowed in the first run
        Run(watch, 1, false, null, 120);

        watch.Update(true, Connected, 120); // second run, no telemetry this time
        Run(watch, 15, true, Connected, 120);
        Assert.False(watch.NoTelemetryWarning);
        Run(watch, 1, true, Connected, 120);
        Assert.True(watch.NoTelemetryWarning);
    }
}
