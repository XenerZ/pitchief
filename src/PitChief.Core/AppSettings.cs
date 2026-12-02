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

    /// <summary>PitChief's own spotter speaks (recorded phrases).</summary>
    public bool OwnSpotter { get; init; } = true;

    /// <summary>PitChief's race engineer speaks (fuel, gaps, position, laps, flags).</summary>
    public bool OwnEngineer { get; init; } = true;

    /// <summary>CrewChief speaks; off = its profile's <c>messages_volume</c> is set to 0 on its next start.</summary>
    public bool CrewChiefVoice { get; init; }

    /// <summary>The audio output by name; null = the system default.</summary>
    public string? AudioDevice { get; init; }

    /// <summary>0–1.</summary>
    public double RadioVolume { get; init; } = 0.8;

    /// <summary>The voice the radio speaks with (a <c>VoiceLibrary</c> id); null = the built-in Piper voice.</summary>
    public string? ActiveVoice { get; init; }

    /// <summary>The voice pack language (<c>pl</c>, <c>en</c>); null = the app's language.</summary>
    public string? VoiceLanguage { get; init; }

    /// <summary>
    /// Per CrewChief profile, its <c>messages_volume</c> before PitChief muted it (−1: the profile had none), restored
    /// to that profile when <see cref="CrewChiefVoice"/> is on again.
    /// </summary>
    public IReadOnlyDictionary<string, double> CrewChiefVolumesBeforeMute { get; init; } = new Dictionary<string, double>();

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
            && OwnSpotter == other.OwnSpotter
            && OwnEngineer == other.OwnEngineer
            && CrewChiefVoice == other.CrewChiefVoice
            && AudioDevice == other.AudioDevice
            && RadioVolume.Equals(other.RadioVolume)
            && VoiceLanguage == other.VoiceLanguage
            && ActiveVoice == other.ActiveVoice
            && CrewChiefVolumesBeforeMute.Count == other.CrewChiefVolumesBeforeMute.Count
            && CrewChiefVolumesBeforeMute.All(p => other.CrewChiefVolumesBeforeMute.TryGetValue(p.Key, out var v) && v.Equals(p.Value))
            && LastLaunchedPid == other.LastLaunchedPid
            && LastLaunchedAt == other.LastLaunchedAt;

    public override int GetHashCode()
        => HashCode.Combine(CrewChiefFolder, LastGameId, LastProfile, Language, SimHubAddress, LastLaunchedPid, DefaultProfiles.Count);
}
