using System.Net;
using PitChief.Core;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Updates;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Supervisor;

public sealed class UpdateCheckerTests : IDisposable
{
    private static readonly Uri Mirror1 = new("https://mirror1.test/feed.xml");
    private static readonly Uri Mirror2 = new("https://mirror2.test/feed.xml");
    private static readonly Uri Mirror3 = new("https://mirror3.test/feed.xml");
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static string Feed(string version = "4.19.5.8", int soundPack = 203) => $"""
        <item>
          <version>{version}</version>
          <title>Crew Chief {version}</title>
          <url>https://example.test/CrewChiefV4-{version}.msi</url>
          <sounds language="en"><voice-messages latest-version="{soundPack}"/></sounds>
        </item>
        """;

    private CrewChiefInstall Install(Version version, string? installedSoundPack = null)
    {
        var folder = Path.Combine(_root, "CrewChief");
        var paths = new CrewChiefPaths(folder, Path.Combine(_root, "Documents"));
        if (installedSoundPack is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(paths.SoundPackVersionPath)!);
            File.WriteAllText(paths.SoundPackVersionPath, installedSoundPack);
        }

        return new CrewChiefInstall(folder, version, paths);
    }

    private static UpdateChecker Checker(StubHttpHandler handler, params Uri[] mirrors)
        => new(new HttpClient(handler), mirrors, TimeSpan.FromMilliseconds(200));

    [Fact]
    public async Task Falls_back_to_next_mirror_on_error_or_timeout()
    {
        var handler = new StubHttpHandler(async (request, ct) =>
        {
            if (request.RequestUri == Mirror1) return StubHttpHandler.Status(HttpStatusCode.InternalServerError);
            if (request.RequestUri == Mirror2)
            {
                await Task.Delay(Timeout.Infinite, ct);
            }

            return StubHttpHandler.Text(Feed());
        });

        var result = await Checker(handler, Mirror1, Mirror2, Mirror3).CheckAsync(Install(new Version(4, 19, 4, 8)), Ct);

        Assert.True(result.FeedReachable);
        Assert.Equal(new Version(4, 19, 5, 8), result.Available?.Version);
        Assert.Equal([Mirror1, Mirror2, Mirror3], handler.Requests);
    }

    [Fact]
    public async Task Falls_back_to_next_mirror_on_malformed_feed()
    {
        var handler = new StubHttpHandler((request, _) => Task.FromResult(
            request.RequestUri == Mirror1 ? StubHttpHandler.Text("<html>captive portal") : StubHttpHandler.Text(Feed())));

        var result = await Checker(handler, Mirror1, Mirror2).CheckAsync(Install(new Version(4, 19, 4, 8)), Ct);

        Assert.True(result.FeedReachable);
        Assert.NotNull(result.Available);
    }

    [Fact]
    public async Task Reports_unreachable_when_all_mirrors_fail()
    {
        var handler = new StubHttpHandler((request, _) => request.RequestUri == Mirror1
            ? Task.FromException<HttpResponseMessage>(new HttpRequestException("no network"))
            : Task.FromResult(StubHttpHandler.Status(HttpStatusCode.NotFound)));

        var result = await Checker(handler, Mirror1, Mirror2).CheckAsync(Install(new Version(4, 19, 4, 8), "202"), Ct);

        Assert.False(result.FeedReachable);
        Assert.Null(result.Available);
        Assert.False(result.SoundPackOutdated);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        var handler = new StubHttpHandler(async (_, ct) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
            return StubHttpHandler.Text(Feed());
        });
        var checker = new UpdateChecker(new HttpClient(handler), [Mirror1, Mirror2], TimeSpan.FromSeconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => checker.CheckAsync(Install(new Version(4, 19, 4, 8)), cts.Token));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("4.19.5.8")]
    [InlineData("4.19.6.0")]
    public async Task No_update_when_installed_version_is_equal_or_newer(string installed)
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Text(Feed("4.19.5.8"))));

        var result = await Checker(handler, Mirror1).CheckAsync(Install(Version.Parse(installed)), Ct);

        Assert.True(result.FeedReachable);
        Assert.Null(result.Available);
    }

    [Fact]
    public async Task Sound_pack_outdated_when_installed_202_and_latest_203()
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Text(Feed(soundPack: 203))));

        var result = await Checker(handler, Mirror1).CheckAsync(Install(new Version(4, 19, 5, 8), "202\r\n"), Ct);

        Assert.True(result.SoundPackOutdated);
        Assert.Null(result.Available);
    }

    [Theory]
    [InlineData("203")]
    [InlineData("204")]
    [InlineData("garbage")]
    [InlineData(null)]
    public async Task Sound_pack_not_outdated_when_current_newer_or_unknown(string? installedSoundPack)
    {
        var handler = new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Text(Feed(soundPack: 203))));

        var result = await Checker(handler, Mirror1).CheckAsync(Install(new Version(4, 19, 5, 8), installedSoundPack), Ct);

        Assert.False(result.SoundPackOutdated);
    }

    [Fact]
    public void Default_mirrors_are_in_documented_order()
    {
        Assert.Equal(
            [
                "https://thecrewchief.org/downloads.php?do=downloadxml",
                "http://167.235.144.28/auto_update_data.xml",
                "https://gitlab.com/mr_belowski/CrewChiefV4/-/raw/gitlab-update-files/auto_update_data_files/secondary/auto_update_data.xml?ref_type=heads",
            ],
            UpdateChecker.DefaultMirrors.Select(m => m.AbsoluteUri));
    }
}
