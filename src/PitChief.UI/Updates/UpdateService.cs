using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PitChief.Voice;

namespace PitChief.UI.Updates;

public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Failed }

/// <summary>A published release: its version, the installer asset and the SHA-256 GitHub computed for it.</summary>
public sealed record UpdateRelease(Version Version, Uri Url, string Sha256);

/// <summary>
/// Looks for a newer PitChief in the GitHub releases of the repository and installs it: downloads the setup, checks its
/// SHA-256 against the digest GitHub reports for the asset, then hands it to <paramref name="launchInstaller"/> (the host
/// starts it and exits). shortcut: the setup is not code-signed, so Windows SmartScreen may warn; integrity rests on
/// HTTPS to github.com and GitHub's digest, upgrade to a signed setup when the app is shared widely.
/// </summary>
public sealed partial class UpdateService(
    HttpClient http, IDownloader downloader, Version current, Func<string, Task> launchInstaller, string folder, ILogger<UpdateService> logger)
{
    /// <summary>Owner and name of the GitHub repository that holds the releases.</summary>
    public const string Repository = "XenerZ/pitchief";

    private readonly Lock _gate = new();

    public event Action? Changed;

    public Version Current { get; } = current;

    public UpdateState State { get; private set; }

    public UpdateRelease? Latest { get; private set; }

    /// <summary>0–1 while downloading.</summary>
    public double Progress { get; private set; }

    public bool IsBusy => State is UpdateState.Checking or UpdateState.Downloading;

    /// <summary>Asks GitHub for the latest release. Never throws; a failure sets <see cref="UpdateState.Failed"/>.</summary>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        if (!Begin(UpdateState.Checking)) return;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
            var release = Parse(json.RootElement);
            Latest = release;
            Set(release.Version > Normalize(Current) ? UpdateState.Available : UpdateState.UpToDate);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidDataException or FormatException or OverflowException
                                      or KeyNotFoundException or InvalidOperationException or TaskCanceledException)
        {
            logger.LogWarning(e, "Update check failed");
            Latest = null;
            Set(UpdateState.Failed);
        }
    }

    /// <summary>Downloads and verifies the available setup, then starts it. Never throws.</summary>
    public async Task InstallAsync(CancellationToken ct = default)
    {
        if (Latest is not { } release || State is not (UpdateState.Available or UpdateState.Failed) || !Begin(UpdateState.Downloading)) return;
        var file = Path.Combine(folder, $"PitChief-Setup-{release.Version}.exe");
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Directory.CreateDirectory(folder);
            await downloader.DownloadAsync(release.Url, file, new Progress<double>(p => { Progress = p; Changed?.Invoke(); }), ct).ConfigureAwait(false);
            string hash;
            await using (var stream = File.OpenRead(file)) hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
            if (!hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded setup does not match GitHub's SHA-256.");
            await launchInstaller(file).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
                                      or System.ComponentModel.Win32Exception or TaskCanceledException)
        {
            logger.LogError(e, "Installing the update failed");
            try { File.Delete(file); } catch (IOException) { }
            Set(UpdateState.Failed);
        }
    }

    // The release JSON is untrusted input that ends in a program being run: only our repository's github.com download
    // links and a well-formed digest pass.
    private static UpdateRelease Parse(JsonElement root)
    {
        var version = Normalize(Version.Parse(root.GetProperty("tag_name").GetString()!.TrimStart('v')));
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (!SetupName().IsMatch(asset.GetProperty("name").GetString() ?? "")) continue;
            var url = new Uri(asset.GetProperty("browser_download_url").GetString()!);
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (url.Scheme != Uri.UriSchemeHttps || url.Host != "github.com" || !url.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.Ordinal))
                throw new InvalidDataException("The release points at a download outside its repository.");
            if (digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) || !Sha256Hex().IsMatch(digest[7..]))
                throw new InvalidDataException("The release has no SHA-256 digest.");
            return new UpdateRelease(version, url, digest[7..]);
        }

        throw new InvalidDataException("The release has no setup file.");
    }

    // 1.2 and 1.2.0.0 are the same version.
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    private bool Begin(UpdateState state)
    {
        lock (_gate)
        {
            if (IsBusy) return false;
            State = state;
        }

        Progress = 0;
        Changed?.Invoke();
        return true;
    }

    private void Set(UpdateState state)
    {
        State = state;
        Changed?.Invoke();
    }

    [GeneratedRegex(@"^PitChief-Setup-[0-9.]+\.exe$")]
    private static partial Regex SetupName();

    [GeneratedRegex("^[0-9A-Fa-f]{64}$")]
    private static partial Regex Sha256Hex();
}
