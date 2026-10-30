namespace PitChief.Supervisor.Watchdog;

/// <summary>
/// One observation of CrewChief's health, taken by the supervisor roughly once per second.
/// </summary>
/// <param name="At">When the sample was taken.</param>
/// <param name="ProcessAlive">False once the CrewChief process is gone.</param>
/// <param name="ExitRequested">True when PitChief itself asked CrewChief to exit (so a dead process is expected).</param>
/// <param name="WindowHung">True when any top-level CrewChief window stopped responding.</param>
/// <param name="TickCount">CrewChief heartbeat counter; null when unavailable.</param>
/// <param name="TickExpected">True when the heartbeat is expected to advance (a game is running).</param>
public sealed record HealthSample(
    DateTimeOffset At,
    bool ProcessAlive,
    bool ExitRequested,
    bool WindowHung,
    long? TickCount,
    bool TickExpected);

public enum WatchdogVerdict
{
    Healthy,
    Restart,
    GiveUp,
}

public sealed record WatchdogDecision(WatchdogVerdict Verdict, string Reason);
