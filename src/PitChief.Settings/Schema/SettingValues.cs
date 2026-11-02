using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PitChief.Settings.Schema;

/// <summary>Converts CrewChief's raw <c>exe.config</c> values to typed JSON values and guesses setting types.</summary>
public static class SettingValues
{
    /// <summary>Type from the key's suffix and the raw default value.</summary>
    public static SettingType InferType(string key, string raw)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(raw);

        if (raw is "True" or "False") return SettingType.Bool;
        if (key.EndsWith("_listprop", StringComparison.Ordinal)) return SettingType.Enum;
        if (key.EndsWith("_path", StringComparison.Ordinal) || key.EndsWith("_exe", StringComparison.Ordinal)
            || key.EndsWith("_folder", StringComparison.Ordinal))
        {
            return SettingType.Path;
        }

        if (long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)) return SettingType.Int;
        if (raw.Contains('.', StringComparison.Ordinal)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            return SettingType.Float;
        }

        return SettingType.String;
    }

    /// <summary>
    /// The JSON value of <paramref name="raw"/> as <paramref name="type"/>; null when it cannot be read as that type.
    /// Floats always carry a decimal point ("5" becomes <c>5.0</c>), as CrewChief writes them.
    /// </summary>
    public static JsonNode? FromRaw(string raw, SettingType type)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return type switch
        {
            SettingType.Bool => bool.TryParse(raw, out var b) ? JsonValue.Create(b) : null,
            SettingType.Int => long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i)
                ? Integer(i)
                : null,
            SettingType.Float => double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? Float(d)
                : null,
            _ => JsonValue.Create(raw),
        };
    }

    /// <summary>A JSON number that keeps a decimal point for whole values (<c>5.0</c>, not <c>5</c>).</summary>
    public static JsonNode Float(double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        if (!text.Contains('.', StringComparison.Ordinal) && !text.Contains('E', StringComparison.Ordinal)) text += ".0";
        return JsonNode.Parse(text)!;
    }

    /// <summary>A JSON integer readable as any .NET number type (a <c>JsonValue.Create(long)</c> is only readable as long).</summary>
    public static JsonNode Integer(long value) => JsonNode.Parse(value.ToString(CultureInfo.InvariantCulture))!;

    /// <summary>The number in a JSON number node, whatever .NET type backs it; null for anything else.</summary>
    public static double? ToDouble(JsonNode? node)
        => node?.GetValueKind() == JsonValueKind.Number
           && double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? d
            : null;

    /// <summary>Type of a value found in a profile but not in the schema.</summary>
    public static SettingType TypeOfJson(string key, JsonNode? value)
    {
        switch (value?.GetValueKind())
        {
            case JsonValueKind.True or JsonValueKind.False:
                return SettingType.Bool;
            case JsonValueKind.Number:
                var text = value.ToJsonString();
                return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.OrdinalIgnoreCase)
                    ? SettingType.Float
                    : SettingType.Int;
            default:
                // Without the list of allowed values a list setting is edited as text.
                var inferred = InferType(key, value?.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : "");
                return inferred is SettingType.Path ? SettingType.Path : SettingType.String;
        }
    }
}
