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
/// <paramref name="Language"/> is the radio language it was written in, the only one it is said in. <paramref name="Speed"/>
/// stretches the recording (1 = as generated) and <paramref name="Expression"/> is Chatterbox's exaggeration.
/// </summary>
public sealed record CustomPhrase(
    string Id,
    string Text,
    CustomPhraseKind Kind,
    IReadOnlyList<PhraseMoment> Moments,
    string Language,
    double Speed = CustomPhrase.DefaultSpeed,
    double Expression = CustomPhrase.DefaultExpression)
{
    public const string IdPrefix = "custom/";
    public const double DefaultSpeed = 1.0;
    public const double MinSpeed = 0.75;
    public const double MaxSpeed = 1.25;

    /// <summary>What every built-in phrase is generated with (voicegen.py loads the voice with it).</summary>
    public const double DefaultExpression = 0.5;
    public const double MinExpression = 0.25;
    // Chatterbox gets unstable above about 0.8 (rushed, slurred, dropped words).
    public const double MaxExpression = 0.8;

    /// <summary>The recording no longer fits the phrase: another text, speed or expression.</summary>
    public bool SoundsDifferentFrom(CustomPhrase other) => Text != other.Text || Speed != other.Speed || Expression != other.Expression;
}
