using System.Globalization;
using System.Text.Json.Nodes;

namespace PitChief.Settings.Schema;

public enum SettingType
{
    Bool,
    Int,
    Float,
    String,
    Enum,
    Path,
}

public enum SettingLevel
{
    Core,
    Advanced,
}

/// <summary>A text in English with an optional Polish translation.</summary>
public sealed record LocalizedText(string En, string? Pl)
{
    /// <summary>The Polish text for a Polish culture when there is one, otherwise the English text.</summary>
    public string Get(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return culture.TwoLetterISOLanguageName == "pl" && !string.IsNullOrWhiteSpace(Pl) ? Pl : En;
    }
}

public sealed record SettingOption(string Value, LocalizedText Label);

/// <summary>One CrewChief setting as the settings screen shows it.</summary>
/// <param name="Games">Game ids (<c>GameCatalog</c>) the setting belongs to; empty means every game.</param>
/// <param name="Managed">Written by PitChief on every CrewChief start, so shown read-only.</param>
/// <param name="Unknown">Found in the profile but not in the schema (e.g. after a CrewChief update).</param>
public sealed record SettingDefinition(
    string Key,
    SettingType Type,
    JsonNode? Default,
    string Group,
    IReadOnlyList<string> Games,
    SettingLevel Level,
    LocalizedText Label,
    LocalizedText Description,
    IReadOnlyList<SettingOption> Options,
    double? Min,
    double? Max,
    double? Step,
    bool Managed,
    bool Unknown)
{
    /// <summary>Whether the setting is shown for <paramref name="gameId"/>; null (no game filter) shows everything.</summary>
    public bool AppliesTo(string? gameId)
        => gameId is null || Games.Count == 0 || Games.Contains(gameId, StringComparer.Ordinal);
}

/// <summary>Setting groups in the order the settings screen lists them; texts are <c>SettingsGroup_&lt;id&gt;</c> in the UI.</summary>
public static class SettingGroups
{
    public const string Advanced = "advanced";

    public const string New = "new";

    public static IReadOnlyList<string> Ordered { get; } =
        ["general", "audio", "spotter", "messages", "fuel", "tyres", "flags", "pit", "speech", "controls", "games", "overlay", Advanced, New];
}
