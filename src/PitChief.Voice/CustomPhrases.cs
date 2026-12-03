namespace PitChief.Voice;

/// <summary>How often a voice says its own phrases (one level per voice; see <c>ChattinessRules</c>).</summary>
public enum Chattiness
{
    Off,
    Rarely,
    Sometimes,
    Often,
}

/// <summary>When a follow-up may be said: right after the radio said the matching call (spec S4a3 §4).</summary>
public enum PhraseMoment
{
    RaceStart,
    PersonalBest,
    LastLap,
    Finish,
    YellowFlag,
    BlueFlag,
    BlackFlag,
    LowFuel,
    ClearAfterFight,
    PositionGained,
    PositionLost,
}

public enum CustomPhraseKind
{
    /// <summary>Said right after one of its moments.</summary>
    FollowUp,

    /// <summary>Said on its own in a quiet moment of a session.</summary>
    Aside,
}

/// <summary>
/// One of a voice's own phrases. <paramref name="Id"/> is <c>custom/&lt;n&gt;</c> (empty for a phrase not saved yet);
/// <paramref name="Language"/> is the radio language it was written in, the only one it is said in.
/// </summary>
public sealed record CustomPhrase(string Id, string Text, CustomPhraseKind Kind, IReadOnlyList<PhraseMoment> Moments, string Language)
{
    public const string IdPrefix = "custom/";
}
