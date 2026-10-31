using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using PitChief.Bridge.Mqtt;

namespace PitChief.Bridge.Telemetry;

/// <summary>Turns a CrewChief MQTT topic and payload into a <see cref="TelemetryMessage"/>.</summary>
public static class TelemetryMessageParser
{
    private const string TopicRoot = "crewchief";
    private const int SegmentCount = 7;

    /// <summary>
    /// Parses <paramref name="inbound"/>. Returns <see langword="false"/> (never throws) when the topic does not have
    /// the 7-segment CrewChief shape or the payload is not an object with a numeric <c>time</c> and a
    /// <c>telemetry</c> object. Single fields of an unexpected kind are kept as-is; <see cref="TelemetryFrame"/>
    /// maps them to <see langword="null"/>.
    /// </summary>
    public static bool TryParse(MqttInbound inbound, [NotNullWhen(true)] out TelemetryMessage? message)
    {
        message = null;
        if (inbound?.Topic is null) return false;
        if (!TryParseTopic(inbound.Topic, out var session)) return false;

        try
        {
            using var document = JsonDocument.Parse(inbound.Payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (!root.TryGetProperty("time", out var time) || !TryReadTime(time, out var timestamp)) return false;
            if (!root.TryGetProperty("telemetry", out var telemetry) || telemetry.ValueKind != JsonValueKind.Object)
                return false;

            var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in telemetry.EnumerateObject())
                fields[property.Name] = property.Value.Clone();

            message = new TelemetryMessage(session, timestamp, fields);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseTopic(string topic, [NotNullWhen(true)] out SessionKey? session)
    {
        session = null;
        var segments = topic.Split('/');
        if (segments.Length != SegmentCount || segments[0] != TopicRoot) return false;
        if (!long.TryParse(segments[2], NumberStyles.None, CultureInfo.InvariantCulture, out var startUnix)) return false;
        if (segments[1].Length == 0 || segments[6].Length == 0) return false;

        session = new SessionKey(segments[1], startUnix, segments[3], segments[4], segments[5], segments[6]);
        return true;
    }

    private static bool TryReadTime(JsonElement element, out DateTimeOffset time)
    {
        time = default;
        if (element.ValueKind != JsonValueKind.Number) return false;

        long millis;
        if (element.TryGetInt64(out var whole)) millis = whole;
        else if (element.TryGetDouble(out var d) && double.IsFinite(d) && Math.Abs(d) < long.MaxValue) millis = (long)d;
        else return false;

        try
        {
            time = DateTimeOffset.FromUnixTimeMilliseconds(millis);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
