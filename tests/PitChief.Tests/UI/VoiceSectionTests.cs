using Bunit;
using PitChief.Core;
using PitChief.Core.Radio;
using PitChief.UI;
using PitChief.UI.Components;

namespace PitChief.Tests.UI;

/// <summary>Settings → Voice: the own spotter and engineer, CrewChief's voice, output, volume, voice language, test.</summary>
[Collection(UiCollection.Name)]
public sealed class VoiceSectionTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private IRenderedComponent<VoiceSection> Render() => _ctx.RenderWithServices<VoiceSection>();

    [Fact]
    public void Toggles_save_at_once()
    {
        var cut = Render();

        cut.Find("#voice-own-spotter").Change(false);
        cut.Find("#voice-own-engineer").Change(false);
        cut.Find("#voice-crewchief").Change(true);
        cut.Find("#voice-volume").Change("50");
        cut.Find("#voice-language").Change("en");

        var saved = _ctx.SettingsStore.Load();
        Assert.False(saved.OwnSpotter);
        Assert.False(saved.OwnEngineer);
        Assert.True(saved.CrewChiefVoice);
        Assert.Equal(0.5, saved.RadioVolume, 3);
        Assert.Equal("en", saved.VoiceLanguage);
    }

    [Fact]
    public void Both_spotters_on_shows_the_warning()
    {
        var cut = Render();
        Assert.Empty(cut.FindAll("#voice-both-warning"));

        cut.Find("#voice-crewchief").Change(true);

        Assert.Contains("jednocześnie", cut.Find("#voice-both-warning").TextContent);
        Assert.NotEmpty(cut.FindAll("#voice-crewchief-note"));
    }

    [Fact]
    public void Missing_pack_is_shown()
    {
        var cut = Render();

        Assert.Contains("Brak paczki głosu", cut.Find("#voice-pack-status").TextContent);
    }

    [Fact]
    public void A_complete_pack_shows_no_warning()
    {
        _ctx.InstallVoicePack("pl", PhraseIds.SpotLeft, PhraseIds.SpotClear);

        var cut = Render();

        Assert.Empty(cut.FindAll("#voice-pack-status"));
    }

    [Fact]
    public void Test_button_plays_left_and_clear()
    {
        _ctx.InstallVoicePack("pl", PhraseIds.SpotLeft, PhraseIds.SpotClear);
        var cut = Render();

        cut.Find("#voice-test").Click();

        cut.WaitForAssertion(() => Assert.Equal([PhraseIds.SpotLeft, PhraseIds.SpotClear], _ctx.Audio.Played));
    }

    [Fact]
    public void Device_list_has_default_first_and_saves_the_choice()
    {
        var cut = Render();

        var options = cut.FindAll("#voice-device option");
        Assert.Equal(["Domyślne", "Headset", "Speakers"], options.Select(o => o.TextContent.Trim()));

        cut.Find("#voice-device").Change("Headset");
        Assert.Equal("Headset", _ctx.SettingsStore.Load().AudioDevice);
        cut.Find("#voice-device").Change("");
        Assert.Null(_ctx.SettingsStore.Load().AudioDevice);
    }

    [Fact]
    public void Texts_in_english()
    {
        var cut = Render();

        _ctx.State.SetCulture(AppState.English);

        cut.WaitForAssertion(() => Assert.Contains("Own spotter", cut.Markup));
    }
}
