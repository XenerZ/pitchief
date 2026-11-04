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

    /// <summary>SimHub's web server (its dashboard address; port set in SimHub's settings).</summary>
    public string SimHubAddress { get; init; } = "http://127.0.0.1:8888";
    /// <summary>Assetto Corsa's folder (track files); null = found through the Steam libraries.</summary>
    public string? AssettoCorsaFolder { get; init; }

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
            && SimHubAddress == other.SimHubAddress
            && AssettoCorsaFolder == other.AssettoCorsaFolder
            && LastLaunchedPid == other.LastLaunchedPid
            && LastLaunchedAt == other.LastLaunchedAt;

    public override int GetHashCode()
        => HashCode.Combine(CrewChiefFolder, LastGameId, LastProfile, Language, SimHubAddress, LastLaunchedPid, DefaultProfiles.Count);
}
