using PitChief.Core;

namespace PitChief.Tests.Fakes;

/// <summary>Settable heartbeat that counts how often the supervisor sampled it.</summary>
public sealed class FakeHeartbeatSource : IHeartbeatSource
{
    private long? _tickCount;

    public long? TickCount
    {
        get
        {
            Reads++;
            return _tickCount;
        }
        set => _tickCount = value;
    }

    public bool TickExpected { get; set; }

    /// <summary>Number of times <see cref="TickCount"/> was read.</summary>
    public int Reads { get; set; }
}
