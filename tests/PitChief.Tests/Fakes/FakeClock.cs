using PitChief.Core;

namespace PitChief.Tests.Fakes;

/// <summary>Settable, advanceable clock for deterministic tests.</summary>
public sealed class FakeClock : IClock
{
    public FakeClock(DateTimeOffset? start = null)
        => UtcNow = start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public DateTimeOffset UtcNow { get; set; }

    public void Advance(TimeSpan by) => UtcNow += by;
}
