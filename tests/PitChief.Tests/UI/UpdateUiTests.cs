using Bunit;
using PitChief.Core;
using PitChief.Tests.Fakes;
using PitChief.UI.Components;
using PitChief.UI.Layout;
using PitChief.UI.Updates;

namespace PitChief.Tests.UI;

/// <summary>The update banner and the Settings → PitChief update row.</summary>
[Collection(UiCollection.Name)]
public sealed class UpdateUiTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private Task Check(string tag) => CheckWith(FakeReleaseHandler.Release(tag, _ctx.UpdateDownloads.ContentSha256));

    private Task CheckWith(string json)
    {
        _ctx.Releases.Json = json;
        return _ctx.Updates.CheckAsync();
    }

    [Fact]
    public async Task The_banner_offers_a_newer_release_and_installing_starts_the_setup()
    {
        await Check("v0.2.0");
        var cut = _ctx.RenderWithServices<UpdateBanner>();

        Assert.Contains("0.2.0", cut.Find("#update-banner").TextContent);
        await cut.InvokeAsync(() => cut.Find("#update-banner-install").Click());
        await Task.Delay(100);

        Assert.Single(_ctx.LaunchedSetups);
    }

    [Fact]
    public async Task The_banner_is_silent_when_up_to_date_or_the_check_failed()
    {
        await Check("v0.1.0");
        var cut = _ctx.RenderWithServices<UpdateBanner>();
        Assert.Empty(cut.FindAll("#update-banner"));

        await CheckWith("<html>");
        cut.Render();
        Assert.Empty(cut.FindAll("#update-banner"));
    }

    [Fact]
    public async Task Settings_show_the_version_and_check_on_request()
    {
        _ctx.Releases.Json = FakeReleaseHandler.Release("v0.1.0", _ctx.UpdateDownloads.ContentSha256);
        var cut = _ctx.RenderWithServices<PitChiefSection>();
        Assert.Contains("0.1.0", cut.Markup);

        await cut.InvokeAsync(() => cut.Find("#update-check").Click());
        await Task.Delay(100);

        Assert.Contains("aktualny", cut.Find("#update-status").TextContent);
        Assert.Single(_ctx.Releases.Requests);
    }

    [Fact]
    public async Task Checking_at_startup_can_be_switched_off_and_is_remembered()
    {
        var cut = _ctx.RenderWithServices<PitChiefSection>();
        Assert.True(_ctx.SettingsStore.Load().CheckUpdates);

        await cut.InvokeAsync(() => cut.Find("#update-auto").Change(false));

        Assert.False(_ctx.SettingsStore.Load().CheckUpdates);
    }
}
