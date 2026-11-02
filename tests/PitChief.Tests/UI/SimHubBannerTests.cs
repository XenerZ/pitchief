using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PitChief.Core.Race;
using PitChief.Tests.SimHub;
using PitChief.UI.Components;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>SimHub problems the user can act on (spec §7, step 0 findings D3-D5).</summary>
[Collection(UiCollection.Name)]
public sealed class SimHubBannerTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private async Task<IRenderedComponent<SimHubBanner>> RenderAsync(string page = "", SimSourceState state = SimSourceState.Live, double? hz = 60)
    {
        _ctx.SimHub.State = state;
        _ctx.SimHub.UpdateHz = hz;
        _ctx.Activate();
        await _ctx.StartBridgeAsync(null);
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(page);
        _ctx.Monitor.Poll();
        return _ctx.RenderWithServices<SimHubBanner>();
    }

    [Fact]
    public async Task Banner_asks_to_start_simhub_when_unavailable()
    {
        var cut = await RenderAsync(state: SimSourceState.Unavailable);

        Assert.Contains("Uruchom SimHub", cut.Find("#simhub-banner-start").TextContent);
        Assert.Contains("http://127.0.0.1:8888", cut.Find("#simhub-banner-start").TextContent);
    }

    [Fact]
    public async Task Banner_is_silent_in_game_menu()
    {
        var cut = await RenderAsync(state: SimSourceState.NoGame);

        Assert.Empty(cut.Markup.Trim());
    }

    [Fact]
    public async Task Banner_reports_a_changed_simhub_format()
    {
        var cut = await RenderAsync("telemetry", SimSourceState.FormatChanged);

        cut.Find("#simhub-banner-format");
    }

    [Fact]
    public async Task Banner_warns_about_crewchiefex_in_ac_without_opponents()
    {
        _ctx.AcCrewChiefExActive = false;
        var cut = await RenderAsync();
        _ctx.Bridge.Service.OnSimHub(SimHubParserTests.Fixture("ac-track.gamedata.json"), "{\"Opponents\":[]}", _ctx.Clock.UtcNow);
        _ctx.Bridge.Service.ProcessPending();
        _ctx.Monitor.Poll();

        cut.WaitForAssertion(() => Assert.Contains("CrewChiefEx", cut.Find("#simhub-banner-crewchiefex").TextContent));
    }

    [Fact]
    public async Task No_crewchiefex_warning_when_the_app_is_on()
    {
        _ctx.AcCrewChiefExActive = true;   // e.g. an AI-less practice: no opponents, nothing to fix
        var cut = await RenderAsync();
        _ctx.Bridge.Service.OnSimHub(SimHubParserTests.Fixture("ac-track.gamedata.json"), "{\"Opponents\":[]}", _ctx.Clock.UtcNow);
        _ctx.Bridge.Service.ProcessPending();
        _ctx.Monitor.Poll();

        cut.WaitForAssertion(() => Assert.Equal(true, _ctx.Monitor.Current.AcCrewChiefExActive));
        Assert.Empty(cut.FindAll("#simhub-banner-crewchiefex"));
    }

    [Fact]
    public async Task Low_rate_notice_shows_detected_hz_on_data_pages_only()
    {
        var live = await RenderAsync("live", hz: 10);
        Assert.Contains("10", live.Find("#simhub-banner-lowrate").TextContent);

        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("settings");
        live.WaitForAssertion(() => Assert.Empty(live.FindAll("#simhub-banner-lowrate")));
    }

    [Fact]
    public async Task No_low_rate_notice_at_60_hz()
    {
        var cut = await RenderAsync("live", hz: 60);

        Assert.Empty(cut.FindAll("#simhub-banner-lowrate"));
    }

    [Fact]
    public void Onboarding_simhub_card_shows_the_state_and_the_crewchiefex_switch()
    {
        _ctx.AcCrewChiefExActive = false;
        _ctx.Monitor.Poll();

        var cut = _ctx.RenderWithServices<Onboarding>();

        Assert.Contains("Nie działa", cut.Find("#onboarding-simhub-state").TextContent);
        Assert.Contains("http://127.0.0.1:8888", cut.Find("#onboarding-simhub").TextContent);
        cut.Find("#onboarding-crewchiefex");
    }
}
