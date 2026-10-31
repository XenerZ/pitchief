using PitChief.Supervisor.Watchdog;

namespace PitChief.Tests.Supervisor;

public class WatchdogPolicyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static HealthSample Sample(
        DateTimeOffset at,
        bool alive = true,
        bool exitRequested = false,
        bool windowHung = false,
        long? tick = null,
        bool tickExpected = false)
        => new(at, alive, exitRequested, windowHung, tick, tickExpected);

    [Fact]
    public void Window_hung_for_9s_is_healthy()
    {
        var policy = new WatchdogPolicy();

        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0, windowHung: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(9), windowHung: true)).Verdict);
    }

    [Fact]
    public void Window_hung_for_10s_requests_restart()
    {
        var policy = new WatchdogPolicy();

        policy.Evaluate(Sample(T0, windowHung: true));
        var decision = policy.Evaluate(Sample(T0.AddSeconds(10), windowHung: true));

        Assert.Equal(WatchdogVerdict.Restart, decision.Verdict);
        Assert.Contains("hung", decision.Reason);
    }

    [Fact]
    public void Unexpected_exit_requests_restart()
    {
        var policy = new WatchdogPolicy();

        var decision = policy.Evaluate(Sample(T0, alive: false, exitRequested: false));

        Assert.Equal(WatchdogVerdict.Restart, decision.Verdict);
        Assert.Contains("exited", decision.Reason);
    }

    [Fact]
    public void Requested_exit_is_healthy()
    {
        var policy = new WatchdogPolicy();

        var decision = policy.Evaluate(Sample(T0, alive: false, exitRequested: true));

        Assert.Equal(WatchdogVerdict.Healthy, decision.Verdict);
    }

    [Fact]
    public void Stalled_tick_for_10s_while_expected_requests_restart()
    {
        var policy = new WatchdogPolicy();

        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0, tick: 5, tickExpected: true)).Verdict);
        // The stall starts at the first sample whose tick equals the previous one.
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(1), tick: 5, tickExpected: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(10), tick: 5, tickExpected: true)).Verdict);
        var decision = policy.Evaluate(Sample(T0.AddSeconds(11), tick: 5, tickExpected: true));

        Assert.Equal(WatchdogVerdict.Restart, decision.Verdict);
        Assert.Contains("tick", decision.Reason);
    }

    [Fact]
    public void Stalled_tick_is_ignored_when_not_expected()
    {
        var policy = new WatchdogPolicy();

        for (var s = 0; s <= 60; s++)
        {
            var decision = policy.Evaluate(Sample(T0.AddSeconds(s), tick: 5, tickExpected: false));
            Assert.Equal(WatchdogVerdict.Healthy, decision.Verdict);
        }
    }

    [Fact]
    public void Advancing_tick_never_requests_restart()
    {
        var policy = new WatchdogPolicy();

        for (var s = 0; s <= 60; s++)
        {
            var decision = policy.Evaluate(Sample(T0.AddSeconds(s), tick: s, tickExpected: true));
            Assert.Equal(WatchdogVerdict.Healthy, decision.Verdict);
        }
    }

    [Fact]
    public void Tick_stall_timer_clears_when_tick_advances_or_is_not_expected_or_missing()
    {
        var policy = new WatchdogPolicy();
        policy.Evaluate(Sample(T0, tick: 5, tickExpected: true));
        policy.Evaluate(Sample(T0.AddSeconds(1), tick: 5, tickExpected: true));

        // Tick advances at 8 s: the stall is over, a new one starts at 9 s.
        policy.Evaluate(Sample(T0.AddSeconds(8), tick: 6, tickExpected: true));
        policy.Evaluate(Sample(T0.AddSeconds(9), tick: 6, tickExpected: true));
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(18), tick: 6, tickExpected: true)).Verdict);

        // Not expected for a moment: the stall is cleared, a new one starts at the next equal sample.
        policy.Evaluate(Sample(T0.AddSeconds(19), tick: 6, tickExpected: false));
        policy.Evaluate(Sample(T0.AddSeconds(20), tick: 6, tickExpected: true));
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(29), tick: 6, tickExpected: true)).Verdict);

        // A missing tick clears the stall as well.
        policy.Evaluate(Sample(T0.AddSeconds(30), tick: null, tickExpected: true));
        policy.Evaluate(Sample(T0.AddSeconds(31), tick: 6, tickExpected: true));
        policy.Evaluate(Sample(T0.AddSeconds(32), tick: 6, tickExpected: true));
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(41), tick: 6, tickExpected: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Restart, policy.Evaluate(Sample(T0.AddSeconds(42), tick: 6, tickExpected: true)).Verdict);
    }

    [Fact]
    public void Hang_timer_resets_when_window_responds_again()
    {
        var policy = new WatchdogPolicy();

        policy.Evaluate(Sample(T0, windowHung: true));
        policy.Evaluate(Sample(T0.AddSeconds(8), windowHung: true));
        policy.Evaluate(Sample(T0.AddSeconds(9), windowHung: false));
        policy.Evaluate(Sample(T0.AddSeconds(10), windowHung: true));

        // 11 s after the first hung sample, but only 1 s into the new hang.
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(11), windowHung: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Restart, policy.Evaluate(Sample(T0.AddSeconds(20), windowHung: true)).Verdict);
    }

    [Fact]
    public void Fourth_restart_within_5_minutes_gives_up()
    {
        var policy = new WatchdogPolicy();
        policy.RecordRestart(T0);
        policy.RecordRestart(T0.AddMinutes(2));
        policy.RecordRestart(T0.AddMinutes(3));

        var decision = policy.Evaluate(Sample(T0.AddMinutes(4), alive: false));

        Assert.Equal(WatchdogVerdict.GiveUp, decision.Verdict);
        Assert.Contains("too many restarts", decision.Reason);
    }

    [Fact]
    public void Third_restart_within_5_minutes_is_still_allowed()
    {
        var policy = new WatchdogPolicy();
        policy.RecordRestart(T0);
        policy.RecordRestart(T0.AddMinutes(1));

        var decision = policy.Evaluate(Sample(T0.AddMinutes(2), alive: false));

        Assert.Equal(WatchdogVerdict.Restart, decision.Verdict);
    }

    [Fact]
    public void Restart_window_slides()
    {
        var policy = new WatchdogPolicy();
        policy.RecordRestart(T0);
        policy.RecordRestart(T0.AddMinutes(1));
        policy.RecordRestart(T0.AddMinutes(2));

        var decision = policy.Evaluate(Sample(T0.AddMinutes(6), alive: false));

        Assert.Equal(WatchdogVerdict.Restart, decision.Verdict);
    }

    [Fact]
    public void Restart_window_partially_slides()
    {
        var policy = new WatchdogPolicy();
        policy.RecordRestart(T0);
        policy.RecordRestart(T0.AddMinutes(1));
        policy.RecordRestart(T0.AddMinutes(2));

        // At 4.9 min all three restarts are still inside the window.
        Assert.Equal(WatchdogVerdict.GiveUp, policy.Evaluate(Sample(T0.AddSeconds(294), alive: false)).Verdict);
        // At 5.5 min only the restart at t=0 has left the window: 2 remain, so a restart is allowed.
        Assert.Equal(WatchdogVerdict.Restart, policy.Evaluate(Sample(T0.AddSeconds(330), alive: false)).Verdict);
    }

    [Fact]
    public void Hang_with_exhausted_restart_budget_gives_up()
    {
        var policy = new WatchdogPolicy();
        policy.RecordRestart(T0);
        policy.RecordRestart(T0.AddSeconds(30));
        policy.RecordRestart(T0.AddSeconds(60));

        policy.Evaluate(Sample(T0.AddSeconds(100), windowHung: true));
        var decision = policy.Evaluate(Sample(T0.AddSeconds(110), windowHung: true));

        Assert.Equal(WatchdogVerdict.GiveUp, decision.Verdict);
    }

    [Fact]
    public void RecordRestart_clears_hang_and_stall_timers()
    {
        var policy = new WatchdogPolicy();
        policy.Evaluate(Sample(T0, windowHung: true));
        policy.Evaluate(Sample(T0.AddSeconds(5), windowHung: true));
        policy.Evaluate(Sample(T0.AddSeconds(6), tick: 5, tickExpected: true));
        policy.Evaluate(Sample(T0.AddSeconds(7), tick: 5, tickExpected: true));

        policy.RecordRestart(T0.AddSeconds(10));

        // The new process gets a fresh 10 s, for both the window hang and the tick stall.
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(11), windowHung: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(12), windowHung: true, tick: 5, tickExpected: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(13), windowHung: true, tick: 5, tickExpected: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(20), windowHung: true, tick: 5, tickExpected: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Restart, policy.Evaluate(Sample(T0.AddSeconds(21), windowHung: true, tick: 5, tickExpected: true)).Verdict);
    }

    [Fact]
    public void Reset_clears_timers_and_restart_history()
    {
        var policy = new WatchdogPolicy();
        policy.RecordRestart(T0);
        policy.RecordRestart(T0.AddSeconds(1));
        policy.RecordRestart(T0.AddSeconds(2));
        policy.Evaluate(Sample(T0.AddSeconds(3), windowHung: true));

        policy.Reset();

        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(13), windowHung: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Restart, policy.Evaluate(Sample(T0.AddSeconds(14), alive: false)).Verdict);
    }

    [Fact]
    public void ResetTimers_clears_hang_and_stall_timers_but_keeps_restart_history()
    {
        var policy = new WatchdogPolicy();
        policy.RecordRestart(T0);
        policy.RecordRestart(T0.AddSeconds(1));
        policy.RecordRestart(T0.AddSeconds(2));
        policy.Evaluate(Sample(T0.AddSeconds(3), windowHung: true, tick: 5, tickExpected: true));
        policy.Evaluate(Sample(T0.AddSeconds(4), windowHung: true, tick: 5, tickExpected: true));

        policy.ResetTimers();

        // Fresh timers: 9 s after the reset is still within the threshold.
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(5), windowHung: true, tick: 5, tickExpected: true)).Verdict);
        Assert.Equal(WatchdogVerdict.Healthy, policy.Evaluate(Sample(T0.AddSeconds(14), windowHung: true, tick: 5, tickExpected: true)).Verdict);
        // The three restarts still count.
        Assert.Equal(WatchdogVerdict.GiveUp, policy.Evaluate(Sample(T0.AddSeconds(15), alive: false)).Verdict);
    }
}
