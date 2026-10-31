namespace PitChief.Bridge.Telemetry;

/// <summary>
/// Identity of a CrewChief session, taken from the MQTT topic
/// <c>crewchief/&lt;driver&gt;/&lt;session start unix s&gt;/&lt;game&gt;/&lt;track&gt;/&lt;car&gt;/&lt;session type&gt;</c>.
/// </summary>
/// <param name="Driver">Driver name segment.</param>
/// <param name="SessionStartUnix">Session start, Unix seconds.</param>
/// <param name="Game">Game name; may contain spaces and parentheses.</param>
/// <param name="Track">Track name; may contain <c>:</c>.</param>
/// <param name="Car">Car name.</param>
/// <param name="SessionType">Session-type segment; <c>NewSession</c> on the first message of a session.</param>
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
