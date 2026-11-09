using Bunit;
using PitChief.Core;
using PitChief.Core.Radio;
using PitChief.UI;
using PitChief.UI.Components;

namespace PitChief.Tests.UI;

/// <summary>Start page: PitChief's own spotter has its own on/off card, like CrewChief's.</summary>
[Collection(UiCollection.Name)]
public sealed class OwnSpotterCardTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private IRenderedComponent<OwnSpotterCard> Render() => _ctx.RenderWithServices<OwnSpotterCard>();

    [Fact]
    public void On_by_default_and_turned_off_with_one_click()
    {
        _ctx.InstallVoicePack("pl", PhraseIds.SpotLeft, PhraseIds.SpotClear);
        var cut = Render();
        Assert.Equal("Włączony", cut.Find("#own-spotter-status .status-text").TextContent.Trim());
        Assert.Contains("orb-running", cut.Find("#own-spotter-orb").ClassList);

        cut.Find("#own-spotter-toggle").Click();

        Assert.False(_ctx.SettingsStore.Load().OwnSpotter);
        Assert.Equal("Wyłączony", cut.Find("#own-spotter-status .status-text").TextContent.Trim());
        Assert.Equal("Włącz", cut.Find("#own-spotter-toggle").TextContent.Trim());

        cut.Find("#own-spotter-toggle").Click();
        Assert.True(_ctx.SettingsStore.Load().OwnSpotter);
    }

    [Fact]
    public void A_missing_voice_pack_is_shown_as_a_problem()
    {
        var cut = Render();

        Assert.Equal("Brak paczki głosu", cut.Find("#own-spotter-status .status-text").TextContent.Trim());
        Assert.Contains("orb-error", cut.Find("#own-spotter-orb").ClassList);
    }

    [Fact]
    public void Chips_show_the_engineer_and_the_voice_language()
    {
        _ctx.SaveSettings(new AppSettings { OwnEngineer = false, VoiceLanguage = "en" });

        var cut = Render();

        Assert.Contains("wył.", cut.Find("#own-spotter-engineer").TextContent);
        Assert.Contains("English", cut.Find("#own-spotter-language").TextContent);
    }

    [Fact]
    public void Both_spotters_speaking_is_warned()
    {
        _ctx.SaveSettings(new AppSettings { CrewChiefVoice = true });

        var cut = Render();

        Assert.Contains("jednocześnie", cut.Find("#own-spotter-both-warning").TextContent);
    }

    [Fact]
    public void Test_button_plays_left_and_clear()
    {
        _ctx.InstallVoicePack("pl", PhraseIds.SpotLeft, PhraseIds.SpotClear);
        var cut = Render();

        cut.Find("#own-spotter-test").Click();

        cut.WaitForAssertion(() => Assert.Equal([PhraseIds.SpotLeft, PhraseIds.SpotClear], _ctx.Audio.Played));
    }

    [Fact]
    public void A_change_in_settings_shows_on_the_card()
    {
        _ctx.InstallVoicePack("pl", PhraseIds.SpotLeft, PhraseIds.SpotClear);
        var cut = Render();

        _ctx.SaveSettings(_ctx.SettingsStore.Load() with { OwnSpotter = false });
        _ctx.Radio.Reload();

        cut.WaitForAssertion(() => Assert.Equal("Wyłączony", cut.Find("#own-spotter-status .status-text").TextContent.Trim()));
    }

    [Fact]
    public void Texts_in_english()
    {
        var cut = Render();

        _ctx.State.SetCulture(AppState.English);

        cut.WaitForAssertion(() => Assert.Contains("PitChief spotter", cut.Markup));
    }
}
