namespace PitChief.Bridge.Telemetry;

/// <summary>
/// Identity of a session (<see cref="PitChief.Bridge.State.SessionTracker"/>): laps, references and fuel are kept under it.
/// </summary>
/// <param name="Driver">The player's name.</param>
/// <param name="SessionStartUnix">Session start, Unix seconds.</param>
/// <param name="Game">Game name; may contain spaces and parentheses.</param>
/// <param name="Track">Track name; may contain <c>:</c>.</param>
/// <param name="Car">Car name.</param>
/// <param name="SessionType">The game's session type name (<c>NewSession</c> only in sessions stored from CrewChief).</param>
public sealed record SessionKey(
    string Driver,
    long SessionStartUnix,
    string Game,
    string Track,
    string Car,
    string SessionType)
{
    /// <summary>Value of the session-type segment CrewChief uses for the first message of a session.</summary>
    public const string NewSessionSegment = "NewSession";

    public bool IsNewSessionMarker => SessionType == NewSessionSegment;
}
