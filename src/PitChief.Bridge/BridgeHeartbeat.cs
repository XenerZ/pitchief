using PitChief.Bridge.SharedMemory;
using PitChief.Core;

namespace PitChief.Bridge;

/// <summary>
/// CrewChief's heartbeat derived from the latest shared-memory snapshot. <see cref="TickExpected"/> is true while
/// the snapshot exists and its <c>UpdateStatus</c> is 2 (updating): before CrewChief first connects to a game the
/// status is 1 and <c>tickCount</c> stays 0; with a game running - and after it closes - the status stays 2 and
/// <c>tickCount</c> keeps advancing. A missing region yields no tick count and no expectation. Thread-safe: written
/// by the bridge consumer, read from anywhere.
/// </summary>
internal sealed class BridgeHeartbeat : IHeartbeatSource
{
    /// <summary><c>UpdateStatus</c> value meaning CrewChief is actively updating.</summary>
    internal const int UpdatingStatus = 2;

    private CrewChiefSharedSnapshot? _snapshot;

    /// <summary>The latest read; null while the region is unavailable (unlike <c>RaceState.CrewChief</c>, never stale).</summary>
    public CrewChiefSharedSnapshot? Snapshot => Volatile.Read(ref _snapshot);

    public long? TickCount => Volatile.Read(ref _snapshot)?.TickCount;

    public bool TickExpected => Volatile.Read(ref _snapshot) is { UpdateStatus: UpdatingStatus };

    /// <summary>Records the latest read; <see langword="null"/> when the region is unavailable.</summary>
    public void Update(CrewChiefSharedSnapshot? snapshot) => Volatile.Write(ref _snapshot, snapshot);
}
