using System.Text.Json;
using PitChief.Bridge.Spotter;

namespace PitChief.Bridge.Recording;

/// <summary>One line of a <c>.pcrec</c> file: a bridge input and when it happened.</summary>
/// <param name="TimeMs">Milliseconds since the recording started.</param>
/// <param name="Kind"><see cref="SimHubKind"/>, <see cref="SimHubLeaderboardKind"/> or <see cref="SharedMemoryKind"/> (<see cref="MqttKind"/> only in old recordings).</param>
/// <param name="Topic">MQTT topic in old recordings; null otherwise.</param>
/// <param name="Payload">A raw SimHub response, or the shared-memory snapshot as JSON (<c>"null"</c> for an unavailable region).</param>
public sealed record RecordedEvent(long TimeMs, string Kind, string? Topic, string Payload)
{
    /// <summary>CrewChief MQTT telemetry in recordings made before SimHub; skipped on replay.</summary>
    public const string MqttKind = "mqtt";
    public const string SharedMemoryKind = "shm";

    /// <summary>A raw <c>/api/GetGamedata</c> response from SimHub (payload = response body).</summary>
    public const string SimHubKind = "simhub";

    /// <summary>A raw <c>/api/GetLeaderboarddata</c> response (the field) fetched for the preceding <see cref="SimHubKind"/>.</summary>
    public const string SimHubLeaderboardKind = "simhub-lb";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);

    internal static string SerializeSnapshot(CrewChiefSharedSnapshot? snapshot) =>
        JsonSerializer.Serialize(snapshot, Json);

    internal static CrewChiefSharedSnapshot? DeserializeSnapshot(string payload) =>
        JsonSerializer.Deserialize<CrewChiefSharedSnapshot>(payload, Json);
}
