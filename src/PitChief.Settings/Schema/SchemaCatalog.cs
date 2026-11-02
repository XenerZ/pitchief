using System.Globalization;
using System.Text.Json.Nodes;

namespace PitChief.Settings.Schema;

/// <summary>
/// Every CrewChief setting the settings screen knows: the generated schema with the hand-written overrides (groups,
/// levels, Polish texts, list options, ranges, managed keys) applied on top.
/// </summary>
public sealed class SchemaCatalog
{
    private const string GeneratedResource = "PitChief.Settings.Schema.settings-schema.generated.json";
    private const string OverridesResource = "PitChief.Settings.Schema.settings-schema.overrides.json";

    private readonly Dictionary<string, SettingDefinition> _byKey;
    private readonly Dictionary<string, LocalizedText> _actions;

    private SchemaCatalog(IReadOnlyList<SettingDefinition> definitions, Dictionary<string, LocalizedText> actions)
    {
        Definitions = definitions;
        _byKey = definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);
        _actions = actions;
    }

    public IReadOnlyList<SettingDefinition> Definitions { get; }

    /// <summary>The schema shipped with PitChief (embedded resources).</summary>
    public static SchemaCatalog LoadEmbedded()
        => FromJson(ReadResource(GeneratedResource), ReadResource(OverridesResource));

    public static SchemaCatalog FromJson(string generated, string overrides)
    {
        var settings = JsonNode.Parse(generated)?["settings"] as JsonObject ?? [];
        var extra = JsonNode.Parse(overrides) as JsonObject ?? [];
        var settingOverrides = extra["settings"] as JsonObject ?? [];

        var definitions = settings
            .Select(s => Build(s.Key, s.Value as JsonObject ?? [], settingOverrides[s.Key] as JsonObject))
            .ToList();

        var actions = new Dictionary<string, LocalizedText>(StringComparer.Ordinal);
        foreach (var (action, node) in extra["actions"] as JsonObject ?? [])
        {
            actions[action] = new LocalizedText(Text(node, "en") ?? action, Text(node, "pl"));
        }

        return new SchemaCatalog(definitions, actions);
    }

    public SettingDefinition? Find(string key) => _byKey.GetValueOrDefault(key);

    /// <summary>All known settings plus the profile's keys the schema does not know (group "new").</summary>
    public IReadOnlyList<SettingDefinition> ForProfile(JsonObject userSettings)
    {
        ArgumentNullException.ThrowIfNull(userSettings);
        var unknown = userSettings
            .Where(p => !p.Key.StartsWith('#') && !_byKey.ContainsKey(p.Key))
            .Select(p => UnknownDefinition(p.Key, p.Value, userSettings))
            .ToList();
        return unknown.Count == 0 ? Definitions : [.. Definitions, .. unknown];
    }

    /// <summary>A copy whose defaults come from the installed CrewChief (newer than the schema after an update).</summary>
    public SchemaCatalog WithInstallDefaults(IReadOnlyDictionary<string, string> defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        var definitions = Definitions
            .Select(d => defaults.TryGetValue(d.Key, out var raw) && SettingValues.FromRaw(raw, d.Type) is { } value
                ? d with { Default = value }
                : d)
            .ToList();
        return new SchemaCatalog(definitions, _actions);
    }

    /// <summary>Label of a controller action; the action name itself when the schema has none.</summary>
    public LocalizedText ActionLabel(string action)
        => _actions.GetValueOrDefault(action) ?? new LocalizedText(action, null);

    private static SettingDefinition Build(string key, JsonObject generated, JsonObject? extra)
    {
        var type = ParseType((string?)extra?["type"] ?? (string?)generated["type"]);
        var defaultValue = generated["default"]?.DeepClone();
        if (type == SettingType.Float && defaultValue?.GetValueKind() == System.Text.Json.JsonValueKind.Number)
            defaultValue = SettingValues.Float(defaultValue.GetValue<double>());

        var options = (extra?["options"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(o => new SettingOption((string?)o["value"] ?? "", new LocalizedText(Text(o, "en") ?? (string?)o["value"] ?? "", Text(o, "pl"))))
            .ToList();

        return new SettingDefinition(
            key,
            type,
            defaultValue,
            (string?)extra?["group"] ?? SettingGroups.Advanced,
            (generated["games"] as JsonArray ?? []).Select(g => (string?)g).OfType<string>().ToList(),
            (string?)extra?["level"] == "core" ? SettingLevel.Core : SettingLevel.Advanced,
            new LocalizedText(Text(extra, "labelEn") ?? LabelFromKey(key), Text(extra, "labelPl")),
            new LocalizedText((string?)generated["descriptionEn"] ?? "", Text(extra, "descriptionPl")),
            options,
            Number(extra, "min"),
            Number(extra, "max"),
            Number(extra, "step"),
            (bool?)extra?["managed"] ?? false,
            Unknown: false);
    }

    private static SettingDefinition UnknownDefinition(string key, JsonNode? value, JsonObject userSettings)
    {
        var description = (userSettings["#" + key] as JsonValue)?.TryGetValue<string>(out var text) == true ? text.Trim() : "";
        return new SettingDefinition(
            key, SettingValues.TypeOfJson(key, value), value?.DeepClone(), SettingGroups.New, GameKeyPrefixes.GamesFor(key),
            SettingLevel.Core, new LocalizedText(LabelFromKey(key), null), new LocalizedText(description, null), [],
            null, null, null, Managed: false, Unknown: true);
    }

    /// <summary><c>tts_setting_listprop</c> → "Tts setting".</summary>
    internal static string LabelFromKey(string key)
    {
        var name = key.EndsWith("_listprop", StringComparison.Ordinal) ? key[..^"_listprop".Length] : key;
        name = name.Replace('_', ' ').Trim();
        return name.Length == 0 ? key : char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];
    }

    private static SettingType ParseType(string? name)
        => Enum.TryParse<SettingType>(name, ignoreCase: true, out var type) ? type : SettingType.String;

    private static string? Text(JsonNode? node, string name)
        => (string?)node?[name] is { Length: > 0 } text ? text : null;

    private static double? Number(JsonNode? node, string name) => node?[name] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    private static string ReadResource(string name)
    {
        using var stream = typeof(SchemaCatalog).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded resource '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
