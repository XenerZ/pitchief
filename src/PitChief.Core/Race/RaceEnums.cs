namespace PitChief.Core.Race;

public enum SessionKind
{
    Unknown,
    Practice,
    Qualifying,
    Race,
    Other,
}

public enum RaceFlag
{
    None,
    Green,
    Yellow,
    Blue,
    White,
    Black,
    Orange,
    Chequered,
}

/// <summary>What the race data source can deliver right now.</summary>
public enum SimSourceState
{
    /// <summary>The source does not answer (SimHub not running, wrong address).</summary>
    Unavailable,

    /// <summary>The source answers but no game session is on (game menu, no game).</summary>
    NoGame,

    Live,

    /// <summary>A game is on but the data no longer has the expected shape (e.g. after a SimHub update).</summary>
    FormatChanged,
}
