namespace PitChief.Supervisor.Updates;

/// <summary>The newest CrewChief release described by the update feed.</summary>
/// <param name="Version">Release version, e.g. 4.19.5.8.</param>
/// <param name="MsiUrl">Where the installer MSI is downloaded from.</param>
/// <param name="ChangelogUrl">Changelog page, when the feed has one.</param>
/// <param name="Title">Human-readable release title from the feed.</param>
/// <param name="LatestSoundPackVersion">Latest English voice-message pack version; null when the feed does not say.</param>
public sealed record UpdateInfo(
    Version Version,
    Uri MsiUrl,
    Uri? ChangelogUrl,
    string Title,
    int? LatestSoundPackVersion);

/// <summary>Outcome of an update check.</summary>
/// <param name="Available">A release newer than the installed one; null when up to date or the feed is unreachable.</param>
/// <param name="FeedReachable">False when every mirror failed.</param>
/// <param name="SoundPackOutdated">The installed sound pack is older than the latest one in the feed.</param>
public sealed record UpdateCheckResult(UpdateInfo? Available, bool FeedReachable, bool SoundPackOutdated);

public enum UpdateOutcome
{
    Installed,
    Failed,
}

/// <summary>Outcome of an MSI install.</summary>
/// <param name="Outcome">Whether the new version is installed.</param>
/// <param name="MsiLogPath">The msiexec verbose log, when msiexec was run.</param>
/// <param name="Message">English explanation for failures and for "restart required".</param>
public sealed record UpdateResult(UpdateOutcome Outcome, string? MsiLogPath, string? Message);
