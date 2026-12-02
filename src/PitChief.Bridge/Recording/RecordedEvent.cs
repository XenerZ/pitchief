using System.Text.Json;

namespace PitChief.Bridge.Recording;

/// <summary>One line of a <c>.pcrec</c> file: a bridge input and when it happened.</summary>
/// <param name="TimeMs">Milliseconds since the recording started.</param>
/// <param name="Kind"><see cref="SimHubKind"/> or <see cref="SimHubLeaderboardKind"/> (<see cref="MqttKind"/> and <see cref="SharedMemoryKind"/> only in old recordings).</param>
/// <param name="Topic">MQTT topic in old recordings; null otherwise.</param>
/// <param name="Payload">A raw SimHub response.</param>
public sealed record RecordedEvent(long TimeMs, string Kind, string? Topic, string Payload)
{
    /// <summary>CrewChief MQTT telemetry in recordings made before SimHub; skipped on replay.</summary>
    public const string MqttKind = "mqtt";
    /// <summary>CrewChief's shared memory in recordings made before PitChief dropped CrewChief; skipped on replay.</summary>
    public const string SharedMemoryKind = "shm";

    /// <summary>A raw <c>/api/GetGamedata</c> response from SimHub (payload = response body).</summary>
    public const string SimHubKind = "simhub";

    /// <summary>A raw <c>/api/GetLeaderboarddata</c> response (the field) fetched for the preceding <see cref="SimHubKind"/>.</summary>
    public const string SimHubLeaderboardKind = "simhub-lb";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);
}
