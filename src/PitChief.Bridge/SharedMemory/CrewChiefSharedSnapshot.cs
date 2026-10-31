namespace PitChief.Bridge.SharedMemory;

/// <summary>Who spoke a phrase. Values match CrewChief's <c>PhraseVoiceType</c>.</summary>
public enum PhraseVoice
{
    Chief = 0,
    Spotter = 1,
    You = 2,
}

/// <summary>
/// One non-empty phrase slot. <paramref name="SequenceId"/> is kept for completeness but real CrewChief always writes
/// 0 there; a phrase is identified by (<paramref name="Time"/>, <paramref name="VoiceName"/>, <paramref name="Text"/>).
/// <paramref name="Voice"/> maps any voice-type value other than 0/1/2 to <see cref="PhraseVoice.Chief"/>.
/// </summary>
public sealed record SharedPhrase(int SequenceId, DateTimeOffset Time, string VoiceName, string Text, PhraseVoice Voice);

/// <summary>One read of the CrewChief shared-memory region.</summary>
/// <param name="UpdateStatus">0 disconnected, 1 connected, 2 updating.</param>
/// <param name="TickRate">Milliseconds between CrewChief updates.</param>
/// <param name="TickCount">Heartbeat counter; stops advancing while the game is not running.</param>
/// <param name="LastPhraseIndex">Slot CrewChief last wrote a phrase to.</param>
/// <param name="Phrases">Populated slots of the 10-entry phrase ring buffer, in slot order.</param>
/// <param name="IsPlaying">Whether a phrase is currently being played.</param>
public sealed record CrewChiefSharedSnapshot(
    int UpdateStatus,
    int TickRate,
    long TickCount,
    int LastPhraseIndex,
    IReadOnlyList<SharedPhrase> Phrases,
    bool IsPlaying);

/// <summary>Source of shared-memory snapshots (the real reader, or a fake in tests).</summary>
public interface ISharedMemorySource
{
    /// <summary>Returns the current snapshot, or <see langword="null"/> when CrewChief's region is not available.</summary>
    CrewChiefSharedSnapshot? TryRead();
}
