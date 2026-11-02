using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PitChief.Settings.Schema;

/// <summary>
/// Builds <c>settings-schema.generated.json</c> from CrewChief's <c>exe.config</c> (keys, defaults) and a profile
/// (English descriptions in <c>#key</c>, JSON value types). Run by <c>tools/SchemaGen</c>; never touches the overrides.
/// </summary>
public static class SchemaGenerator
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Generate(string exeConfigPath, string profilePath)
    {
        var defaults = ExeConfigReader.ReadDefaults(exeConfigPath);
        var profile = JsonNode.Parse(File.ReadAllText(profilePath))?["userSettings"] as JsonObject ?? [];

        var settings = new JsonObject();
        foreach (var (key, raw) in defaults.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var type = SettingValues.InferType(key, raw);
            // exe.config writes 5.0 as "5"; the profile's JSON number shows it is a float.
            if (type == SettingType.Int && profile[key] is { } value
                && SettingValues.TypeOfJson(key, value) == SettingType.Float)
            {
                type = SettingType.Float;
            }

            settings[key] = new JsonObject
            {
                ["type"] = TypeName(type),
                ["default"] = SettingValues.FromRaw(raw, type) ?? JsonValue.Create(raw),
                ["games"] = new JsonArray([.. GameKeyPrefixes.GamesFor(key).Select(g => (JsonNode)JsonValue.Create(g))]),
                ["descriptionEn"] = Description(profile, key),
            };
        }

        return new JsonObject { ["settings"] = settings }.ToJsonString(WriteOptions);
    }

    /// <summary>First key segments seen at least three times that <see cref="GameKeyPrefixes"/> does not know.</summary>
    public static IReadOnlyList<string> UnknownPrefixes(IEnumerable<string> keys)
        => keys.Where(k => GameKeyPrefixes.TokenOf(k) is null)
            .Select(k => k.Split('_')[0])
            .GroupBy(p => p, StringComparer.Ordinal)
            .Where(g => g.Count() >= 3)
            .Select(g => g.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

    internal static string TypeName(SettingType type) => type.ToString().ToLowerInvariant();

    private static string Description(JsonObject profile, string key)
        => (profile["#" + key] as JsonValue)?.TryGetValue<string>(out var text) == true
            ? text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Trim().Replace("  ", " ", StringComparison.Ordinal)
            : string.Empty;
}
