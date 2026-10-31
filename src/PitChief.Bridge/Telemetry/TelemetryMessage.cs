using System.Text.Json;

namespace PitChief.Bridge.Telemetry;

/// <summary>A parsed CrewChief telemetry message: session identity, timestamp and the raw field values.</summary>
/// <param name="Session">Session identity from the topic.</param>
/// <param name="Time">Payload <c>time</c> (Unix milliseconds) as a UTC timestamp.</param>
/// <param name="Fields">Cloned elements of the payload's <c>telemetry</c> object, keyed by field name; safe to keep.</param>
public sealed record TelemetryMessage(
    SessionKey Session,
    DateTimeOffset Time,
    IReadOnlyDictionary<string, JsonElement> Fields);
