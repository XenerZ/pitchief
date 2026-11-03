using System.Text.Json;
using System.Text.Json.Nodes;

namespace PitChief.SimHub;

/// <summary>
/// Cuts SimHub responses down to the fields <see cref="SimHubParser"/> reads (<see cref="SimHubParser.UsedFields"/>),
/// so recordings become small test fixtures. Unparseable input is returned unchanged.
/// </summary>
public static class SimHubPrune
{
    public static string GameData(string json)
    {
        if (Parse(json) is not JsonObject root) return json;
        var (rootFields, newDataFields, _, _) = SimHubParser.UsedFields;
        Keep(root, rootFields);
        if (root["NewData"] is JsonObject data) Keep(data, newDataFields);
        return root.ToJsonString();
    }

    public static string Leaderboard(string json)
    {
        if (Parse(json) is not JsonObject root) return json;
        var (_, _, leaderboardFields, opponentFields) = SimHubParser.UsedFields;
        Keep(root, leaderboardFields);
        if (root["Opponents"] is JsonArray opponents)
            foreach (var o in opponents.OfType<JsonObject>()) Keep(o, opponentFields);
        return root.ToJsonString();
    }

    private static void Keep(JsonObject o, IReadOnlySet<string> fields)
    {
        foreach (var name in o.Select(p => p.Key).Where(k => !fields.Contains(k)).ToList()) o.Remove(name);
    }

    private static JsonNode? Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
