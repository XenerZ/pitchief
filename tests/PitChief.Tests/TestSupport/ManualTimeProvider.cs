namespace PitChief.Tests.TestSupport;

/// <summary>A clock the test sets and moves on; its timers never fire (like <see cref="StoppedTimeProvider"/>).</summary>
public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly StoppedTimeProvider _timers = new();

    public DateTimeOffset Now { get; set; } = start;

    public void Advance(TimeSpan by) => Now += by;

    public override DateTimeOffset GetUtcNow() => Now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        => _timers.CreateTimer(callback, state, dueTime, period);
}
