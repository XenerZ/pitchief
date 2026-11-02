using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Core.Input;
using PitChief.Settings.Schema;

namespace PitChief.Settings.Draft;

/// <summary>
/// The not yet applied edits of one profile. Effective value = draft, else the profile's value, else the default.
/// Not thread-safe: used from the UI.
/// </summary>
/// <param name="userSettings">The profile's <c>userSettings</c> object as read from disk (not modified).</param>
public sealed class SettingsDraft(SchemaCatalog catalog, string profile, JsonObject userSettings)
{
    private readonly Dictionary<string, JsonNode?> _changes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ButtonPress?> _bindings = new(StringComparer.Ordinal);
    private JsonObject _saved = userSettings;
    private Dictionary<string, SettingDefinition> _definitions = Index(catalog, userSettings);

    public event Action? Changed;

    public string Profile { get; } = profile;

    public SchemaCatalog Catalog { get; } = catalog;

    /// <summary>All settings of the profile (schema plus unknown keys).</summary>
    public IReadOnlyCollection<SettingDefinition> Definitions => _definitions.Values;

    public IReadOnlyDictionary<string, JsonNode?> Changes => _changes;

    /// <summary>Action → new button (null removes the assignment).</summary>
    public IReadOnlyDictionary<string, ButtonPress?> BindingChanges => _bindings;

    public int Count => _changes.Count + _bindings.Count;

    public SettingDefinition? Definition(string key) => _definitions.GetValueOrDefault(key);

    /// <summary>The value in the profile file, or null when the file does not set it.</summary>
    public JsonNode? Saved(string key) => _saved[key];

    public JsonNode? Effective(string key)
        => _changes.TryGetValue(key, out var value) ? value : SavedOrDefault(key);

    /// <summary>The effective value differs from the default.</summary>
    public bool IsChanged(string key)
        => Definition(key) is { } d && !JsonNode.DeepEquals(Effective(key), d.Default);

    public bool IsPending(string key) => _changes.ContainsKey(key);

    public ValidationResult Set(string key, JsonNode? value)
    {
        if (Definition(key) is not { } d) return ValidationResult.Error("SettingsUnknown");
        if (d.Managed) return ValidationResult.Error("SettingsManaged");

        var (normalized, result) = Validate(d, value);
        if (result.Kind == ValidationKind.Error) return result;

        Store(key, normalized);
        return result;
    }

    /// <summary>Parses text typed by the user (comma or dot as the decimal separator) and sets it.</summary>
    public ValidationResult SetText(string key, string text, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(culture);
        if (Definition(key) is not { } d) return ValidationResult.Error("SettingsUnknown");

        var trimmed = text.Trim();
        JsonNode? value;
        switch (d.Type)
        {
            case SettingType.Bool:
                if (!bool.TryParse(trimmed, out var b)) return ValidationResult.Error("SettingsInvalidValue");
                value = JsonValue.Create(b);
                break;
            case SettingType.Int:
                if (!long.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i))
                    return ValidationResult.Error("SettingsInvalidNumber");
                value = SettingValues.Integer(i);
                break;
            case SettingType.Float:
                if (!double.TryParse(trimmed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                    return ValidationResult.Error("SettingsInvalidNumber");
                value = JsonValue.Create(f);
                break;
            default:
                value = JsonValue.Create(text);
                break;
        }

        return Set(key, value);
    }

    public void ResetToDefault(string key)
    {
        if (Definition(key) is { Managed: false } d) Store(key, d.Default?.DeepClone());
    }

    public void SetBinding(string action, ButtonPress? press)
    {
        _bindings[action] = press;
        Changed?.Invoke();
    }

    public void Discard()
    {
        _changes.Clear();
        _bindings.Clear();
        Changed?.Invoke();
    }

    /// <summary>Takes a new state of the file (written elsewhere); edits stay, except those the file now already has.</summary>
    public void Rebase(JsonObject newUserSettings)
    {
        ArgumentNullException.ThrowIfNull(newUserSettings);
        _saved = newUserSettings;
        _definitions = Index(Catalog, newUserSettings);
        foreach (var key in _changes.Where(c => JsonNode.DeepEquals(c.Value, SavedOrDefault(c.Key))).Select(c => c.Key).ToList())
            _changes.Remove(key);
        Changed?.Invoke();
    }

    private JsonNode? SavedOrDefault(string key) => _saved[key] ?? Definition(key)?.Default;

    private void Store(string key, JsonNode? value)
    {
        if (JsonNode.DeepEquals(value, SavedOrDefault(key))) _changes.Remove(key);
        else _changes[key] = value;
        Changed?.Invoke();
    }

    private static (JsonNode? Value, ValidationResult Result) Validate(SettingDefinition d, JsonNode? value)
    {
        var kind = value?.GetValueKind();
        switch (d.Type)
        {
            case SettingType.Bool:
                return kind is JsonValueKind.True or JsonValueKind.False
                    ? (value!.DeepClone(), ValidationResult.Ok)
                    : (null, ValidationResult.Error("SettingsInvalidValue"));

            case SettingType.Int:
            case SettingType.Float:
                if (SettingValues.ToDouble(value) is not { } number) return (null, ValidationResult.Error("SettingsInvalidNumber"));
                if (d.Type == SettingType.Int && number != Math.Floor(number)) return (null, ValidationResult.Error("SettingsInvalidNumber"));
                if (number < d.Min || number > d.Max) return (null, ValidationResult.Error("SettingsOutOfRange"));
                return d.Type == SettingType.Float
                    ? (SettingValues.Float(number), ValidationResult.Ok)
                    : (SettingValues.Integer((long)number), ValidationResult.Ok);

            case SettingType.Enum:
                if (kind != JsonValueKind.String) return (null, ValidationResult.Error("SettingsInvalidOption"));
                var option = value!.GetValue<string>();
                return d.Options.Count == 0 || d.Options.Any(o => o.Value == option)
                    ? (value.DeepClone(), ValidationResult.Ok)
                    : (null, ValidationResult.Error("SettingsInvalidOption"));

            case SettingType.Path:
                if (kind != JsonValueKind.String) return (null, ValidationResult.Error("SettingsInvalidValue"));
                var path = Environment.ExpandEnvironmentVariables(value!.GetValue<string>()).Trim('"');
                return path.Length == 0 || File.Exists(path) || Directory.Exists(path)
                    ? (value.DeepClone(), ValidationResult.Ok)
                    : (value.DeepClone(), ValidationResult.Warning("SettingsPathMissing"));

            default:
                return kind == JsonValueKind.String
                    ? (value!.DeepClone(), ValidationResult.Ok)
                    : (null, ValidationResult.Error("SettingsInvalidValue"));
        }
    }

    private static Dictionary<string, SettingDefinition> Index(SchemaCatalog catalog, JsonObject userSettings)
        => catalog.ForProfile(userSettings).ToDictionary(d => d.Key, StringComparer.Ordinal);
}
