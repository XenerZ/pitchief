namespace PitChief.Core;

public sealed record AppSettings
{
    public string? CrewChiefFolder { get; init; }
    public string? LastGameId { get; init; }
    public string? LastProfile { get; init; }
    public string Language { get; init; } = "pl";
    public bool ReplaceShortcuts { get; init; }

    /// <summary>The user answered the one-time "replace CrewChief's shortcuts?" question (onboarding or the Start page).</summary>
    public bool ShortcutsAsked { get; init; }

    /// <summary>Game id → profile the Start page picks for that game.</summary>
    public IReadOnlyDictionary<string, string> DefaultProfiles { get; init; } = new Dictionary<string, string>();

    public int BrokerPort { get; init; } = 1883;
    public string DriverTopicName { get; init; } = "pitchief";
    public int? LastLaunchedPid { get; init; }
    public DateTimeOffset? LastLaunchedAt { get; init; }

    /// <summary>Value equality, including the contents of <see cref="DefaultProfiles"/> (records compare it by reference).</summary>
    public bool Equals(AppSettings? other)
        => other is not null
            && CrewChiefFolder == other.CrewChiefFolder
            && LastGameId == other.LastGameId
            && LastProfile == other.LastProfile
            && Language == other.Language
            && ReplaceShortcuts == other.ReplaceShortcuts
            && ShortcutsAsked == other.ShortcutsAsked
            && DefaultProfiles.Count == other.DefaultProfiles.Count
            && DefaultProfiles.All(p => other.DefaultProfiles.TryGetValue(p.Key, out var v) && v == p.Value)
            && BrokerPort == other.BrokerPort
            && DriverTopicName == other.DriverTopicName
            && LastLaunchedPid == other.LastLaunchedPid
            && LastLaunchedAt == other.LastLaunchedAt;

    public override int GetHashCode()
        => HashCode.Combine(CrewChiefFolder, LastGameId, LastProfile, Language, BrokerPort, DriverTopicName, LastLaunchedPid, DefaultProfiles.Count);
}
