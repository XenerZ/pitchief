using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Tests.Fakes;
using PitChief.UI.Updates;

namespace PitChief.Tests.UI;

/// <summary>Checking GitHub releases for a newer PitChief and installing it (never touches the network or the real setup).</summary>
public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-update-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDownloader _downloader = new() { Content = "setup"u8.ToArray() };
    private readonly List<string> _launched = [];
    private readonly FakeReleaseHandler _handler = new();

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private UpdateService Service(string version = "0.1.0") => new(
        new HttpClient(_handler), _downloader, Version.Parse(version), file => { _launched.Add(file); return Task.CompletedTask; },
        Path.Combine(_root, "updates"), NullLogger<UpdateService>.Instance);

    private string Release(string tag = "v0.2.0", string? url = null, string? digest = "", string name = "PitChief-Setup-0.2.0.exe")
    {
        digest = digest == "" ? "sha256:" + _downloader.ContentSha256 : digest;
        var digestJson = digest is null ? "" : $", \"digest\": \"{digest}\"";
        return $$"""{ "tag_name": "{{tag}}", "assets": [ { "name": "{{name}}", "browser_download_url": "{{url ?? $"https://github.com/{UpdateService.Repository}/releases/download/{tag}/{name}"}}"{{digestJson}} } ] }""";
    }

    [Fact]
    public async Task A_newer_release_is_offered_with_its_setup_and_digest()
    {
        _handler.Json = Release();
        var service = Service();

        await service.CheckAsync();

        Assert.Equal(UpdateState.Available, service.State);
        Assert.Equal(new Version(0, 2, 0), service.Latest!.Version);
        Assert.Equal(_downloader.ContentSha256, service.Latest.Sha256, ignoreCase: true);
        Assert.EndsWith("/releases/latest", _handler.Requests.Single());
    }

    [Theory]
    [InlineData("0.2.0", "v0.2.0")]
    [InlineData("0.2.0.0", "v0.2.0")]
    [InlineData("0.3.0", "v0.2.0")]
    public async Task The_same_or_an_older_release_is_up_to_date(string current, string tag)
    {
        _handler.Json = Release(tag);
        var service = Service(current);

        await service.CheckAsync();

        Assert.Equal(UpdateState.UpToDate, service.State);
    }

    [Theory]
    [InlineData("download outside the repository", "https://github.com/someone/else/releases/download/v0.2.0/PitChief-Setup-0.2.0.exe", "")]
    [InlineData("not https", "http://github.com/XenerZ/pitchief/releases/download/v0.2.0/PitChief-Setup-0.2.0.exe", "")]
    [InlineData("another host", "https://evil.example/XenerZ/pitchief/releases/download/v0.2.0/PitChief-Setup-0.2.0.exe", "")]
    [InlineData("no digest", null, null)]
    [InlineData("a malformed digest", null, "sha256:zz")]
    public async Task A_release_that_cannot_be_trusted_is_refused(string why, string? url, string? digest)
    {
        _handler.Json = Release(url: url, digest: digest);
        var service = Service();

        await service.CheckAsync();

        Assert.True(service.State == UpdateState.Failed, why);
        Assert.Null(service.Latest);
    }

    [Theory]
    [InlineData("a failed request")]
    [InlineData("a broken body")]
    public async Task A_failed_check_is_reported_and_never_thrown(string failure)
    {
        if (failure == "a failed request") _handler.Status = HttpStatusCode.Forbidden;
        else _handler.Json = "<html>";
        var service = Service();

        await service.CheckAsync();

        Assert.Equal(UpdateState.Failed, service.State);
    }

    [Fact]
    public async Task Installing_downloads_checks_the_hash_and_starts_the_setup()
    {
        _handler.Json = Release();
        var service = Service();
        await service.CheckAsync();

        await service.InstallAsync();

        var file = Assert.Single(_launched);
        Assert.Equal("setup", File.ReadAllText(file));
        Assert.Equal(service.Latest!.Url, _downloader.Urls.Single());
    }

    [Fact]
    public async Task A_setup_that_does_not_match_the_digest_is_deleted_and_never_started()
    {
        _handler.Json = Release(digest: "sha256:" + Convert.ToHexString(SHA256.HashData("other"u8)));
        var service = Service();
        await service.CheckAsync();

        await service.InstallAsync();

        Assert.Empty(_launched);
        Assert.Equal(UpdateState.Failed, service.State);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "updates")));
    }

    [Fact]
    public async Task Nothing_is_installed_without_an_available_release()
    {
        var service = Service();

        await service.InstallAsync();

        Assert.Empty(_launched);
        Assert.Empty(_downloader.Urls);
    }
}
