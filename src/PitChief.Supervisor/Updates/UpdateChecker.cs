using System.Xml;
using PitChief.Supervisor.Installation;

namespace PitChief.Supervisor.Updates;

/// <summary>Asks the update feed mirrors, in order, whether a newer CrewChief exists.</summary>
/// <param name="http">Client used for all requests.</param>
/// <param name="mirrors">Feed URLs, tried in order until one answers with a valid feed.</param>
/// <param name="mirrorTimeout">Time allowed per mirror; defaults to 5 seconds.</param>
public sealed class UpdateChecker(HttpClient http, IReadOnlyList<Uri> mirrors, TimeSpan? mirrorTimeout = null)
{
    private static readonly TimeSpan DefaultMirrorTimeout = TimeSpan.FromSeconds(5);

    public static IReadOnlyList<Uri> DefaultMirrors { get; } =
    [
        new("https://thecrewchief.org/downloads.php?do=downloadxml"),
        new("http://167.235.144.28/auto_update_data.xml"),
        new("https://gitlab.com/mr_belowski/CrewChiefV4/-/raw/gitlab-update-files/auto_update_data_files/secondary/auto_update_data.xml?ref_type=heads"),
    ];

    public async Task<UpdateCheckResult> CheckAsync(CrewChiefInstall install, CancellationToken ct)
    {
        foreach (var mirror in mirrors)
        {
            var info = await TryFetchAsync(mirror, ct);
            if (info is null) continue;

            return new UpdateCheckResult(
                info.Version > install.Version ? info : null,
                FeedReachable: true,
                SoundPackStatus.IsOutdated(install.Paths, info.LatestSoundPackVersion));
        }

        return new UpdateCheckResult(null, FeedReachable: false, SoundPackOutdated: false);
    }

    /// <summary>The feed from one mirror, or null on any HTTP error, timeout or malformed feed. Caller cancellation propagates.</summary>
    private async Task<UpdateInfo?> TryFetchAsync(Uri mirror, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(mirrorTimeout ?? DefaultMirrorTimeout);
        try
        {
            var xml = await http.GetStringAsync(mirror, timeout.Token);
            return UpdateFeedParser.Parse(xml);
        }
        catch (Exception e) when (
            !ct.IsCancellationRequested
            && e is HttpRequestException or OperationCanceledException or XmlException or FormatException)
        {
            return null;
        }
    }
}
