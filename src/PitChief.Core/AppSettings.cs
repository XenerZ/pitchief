namespace PitChief.Core;

/// <summary>
/// PitChief's own settings (<c>pitchief.json</c>). Keys of older versions (the CrewChief folder, profiles, shortcuts,
/// CrewChief's voice) are ignored when read and dropped at the next save.
/// </summary>
public sealed record AppSettings
{
    public string Language { get; init; } = "pl";

    /// <summary>SimHub's web server (its dashboard address; port set in SimHub's settings).</summary>
    public string SimHubAddress { get; init; } = "http://127.0.0.1:8888";

    /// <summary>Assetto Corsa's folder (track files); null = found through the Steam libraries.</summary>
    public string? AssettoCorsaFolder { get; init; }

    /// <summary>PitChief's own spotter speaks (recorded phrases).</summary>
    public bool OwnSpotter { get; init; } = true;

    /// <summary>PitChief's race engineer speaks (fuel, gaps, position, laps, flags).</summary>
    public bool OwnEngineer { get; init; } = true;

    /// <summary>The audio output by name; null = the system default.</summary>
    public string? AudioDevice { get; init; }

    /// <summary>0–1.</summary>
    public double RadioVolume { get; init; } = 0.8;

    /// <summary>The voice the radio speaks with (a <c>VoiceLibrary</c> id); null = the built-in Piper voice.</summary>
    public string? ActiveVoice { get; init; }

    /// <summary>The voice pack language (<c>pl</c>, <c>en</c>); null = the app's language.</summary>
    public string? VoiceLanguage { get; init; }

    /// <summary>Ask GitHub for a newer PitChief when it starts.</summary>
    public bool CheckUpdates { get; init; } = true;
}
