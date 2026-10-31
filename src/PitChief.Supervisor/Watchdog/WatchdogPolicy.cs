namespace PitChief.Supervisor.Watchdog;

/// <summary>
/// Pure decision logic of the CrewChief watchdog: given health samples, decides whether to restart
/// CrewChief or to give up. Performs no I/O; time comes only from <see cref="HealthSample.At"/> and
/// <see cref="RecordRestart"/>.
/// </summary>
/// <remarks>
/// Not thread-safe by design: the supervisor serialises all calls to <see cref="Evaluate"/>,
/// <see cref="RecordRestart"/>, <see cref="Reset"/> and <see cref="ResetTimers"/>.
/// </remarks>
public sealed class WatchdogPolicy
{
    /// <summary>A bad state must last at least this long before a restart is requested.</summary>
    public static readonly TimeSpan HangThreshold = TimeSpan.FromSeconds(10);

    /// <summary>Restarts allowed within <see cref="RestartWindow"/>; one more gives <see cref="WatchdogVerdict.GiveUp"/>.</summary>
    public const int MaxRestarts = 3;

    /// <summary>Sliding window over which restarts are counted.</summary>
    public static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(5);

    private readonly List<DateTimeOffset> _restarts = [];
    private DateTimeOffset? _hungSince;
    private DateTimeOffset? _tickStalledSince;
    private long? _lastTick;

    public WatchdogDecision Evaluate(HealthSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);

        if (!sample.ProcessAlive)
        {
            ClearBadStates();
            return sample.ExitRequested
                ? Healthy
                : RestartOrGiveUp(sample.At, "CrewChief exited unexpectedly");
        }

        var hung = TrackHang(sample);
        var stalled = TrackTickStall(sample);

        if (hung)
        {
            return RestartOrGiveUp(sample.At, $"CrewChief window hung for at least {HangThreshold.TotalSeconds:0} s");
        }

        if (stalled)
        {
            return RestartOrGiveUp(sample.At, $"CrewChief tick stalled for at least {HangThreshold.TotalSeconds:0} s");
        }

        return Healthy;
    }

    /// <summary>
    /// Records that the supervisor restarted CrewChief at <paramref name="at"/>. Also clears the hang and
    /// stall timers so the new process gets a fresh <see cref="HangThreshold"/>.
    /// </summary>
    public void RecordRestart(DateTimeOffset at)
    {
        _restarts.Add(at);
        ClearBadStates();
    }

    /// <summary>Forgets all timers and the restart history.</summary>
    public void Reset()
    {
        _restarts.Clear();
        ClearBadStates();
    }

    /// <summary>
    /// Forgets the hang and tick-stall timers but keeps the restart history, e.g. after a system sleep: timers measured
    /// across it are meaningless, but the restarts before it still count towards <see cref="MaxRestarts"/>.
    /// </summary>
    public void ResetTimers() => ClearBadStates();

    private static WatchdogDecision Healthy { get; } = new(WatchdogVerdict.Healthy, "healthy");

    private bool TrackHang(HealthSample sample)
    {
        if (!sample.WindowHung)
        {
            _hungSince = null;
            return false;
        }

        _hungSince ??= sample.At;
        return sample.At - _hungSince.Value >= HangThreshold;
    }

    private bool TrackTickStall(HealthSample sample)
    {
        var previous = _lastTick;
        _lastTick = sample.TickCount;

        // A stall starts at the first sample whose tick equals the previous sample's tick while the
        // tick is expected. Any increase, a missing tick or TickExpected=false clears it.
        var stalling = sample.TickExpected && sample.TickCount is { } tick && previous == tick;
        if (!stalling)
        {
            _tickStalledSince = null;
            return false;
        }

        _tickStalledSince ??= sample.At;
        return sample.At - _tickStalledSince.Value >= HangThreshold;
    }

    private WatchdogDecision RestartOrGiveUp(DateTimeOffset now, string reason)
    {
        var windowStart = now - RestartWindow;
        var recent = _restarts.Count(restartAt => restartAt > windowStart);
        return recent >= MaxRestarts
            ? new WatchdogDecision(
                WatchdogVerdict.GiveUp,
                $"too many restarts ({recent} within {RestartWindow.TotalMinutes:0} min); last cause: {reason}")
            : new WatchdogDecision(WatchdogVerdict.Restart, reason);
    }

    private void ClearBadStates()
    {
        _hungSince = null;
        _tickStalledSince = null;
        _lastTick = null;
    }
}
