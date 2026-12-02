using Bunit;
using PitChief.UI;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>Settings: PitChief's own groups only (Voice, PitChief), nothing of CrewChief's profiles.</summary>
[Collection(UiCollection.Name)]
public sealed class SettingsPageTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private IRenderedComponent<SettingsPage> Render() => _ctx.RenderWithServices<SettingsPage>();

    private static void OpenGroup(IRenderedComponent<SettingsPage> cut, string group) => cut.Find($".settings-group[data-group='{group}']").Click();

    [Fact]
    public void Only_the_voice_and_pitchief_groups_exist_and_voice_is_first()
    {
        var cut = Render();

        Assert.Equal(["voice", "pitchief"], cut.FindAll(".settings-group").Select(g => g.GetAttribute("data-group")));
        Assert.NotNull(cut.Find("#voice-own-spotter"));
        Assert.Empty(cut.FindAll("#settings-profile"));
        Assert.Empty(cut.FindAll("#voice-crewchief"));
    }

    [Fact]
    public void PitChief_group_has_no_crewchief_folder_or_shortcuts()
    {
        var cut = Render();

        OpenGroup(cut, "pitchief");

        Assert.NotNull(cut.Find("#pc-simhub"));
        Assert.Empty(cut.FindAll("#pc-folder"));
        Assert.Empty(cut.FindAll("#pc-shortcuts"));
    }

    [Fact]
    public void PitChief_section_saves_immediately_and_validates_the_simhub_address()
    {
        var cut = Render();
        OpenGroup(cut, "pitchief");

        foreach (var bad in new[] { "8888", "ftp://x", "localhost" })
        {
            cut.Find("#pc-simhub").Change(bad);
            cut.Find("#pc-simhub-error");
            Assert.Equal("http://127.0.0.1:8888", _ctx.SettingsStore.Load().SimHubAddress);
        }

        cut.Find("#pc-simhub").Change("http://192.168.1.5:8888/");
        Assert.Empty(cut.FindAll("#pc-simhub-error"));
        Assert.Equal("http://192.168.1.5:8888", _ctx.SettingsStore.Load().SimHubAddress);
        cut.Find("#pc-restart-note");

        cut.Find("#pc-language-en").Click();
        Assert.Equal("en", _ctx.SettingsStore.Load().Language);
    }

    [Fact]
    public void Ac_folder_setting_rejects_a_folder_without_tracks()
    {
        var cut = Render();
        OpenGroup(cut, "pitchief");
        var ac = Path.Combine(_ctx.Root, "ac");
        Directory.CreateDirectory(ac);
        _ctx.FolderPicker.NextResult = ac;

        cut.Find("#pc-ac-folder").Click();

        cut.Find("#pc-ac-folder-error");
        Assert.Null(_ctx.SettingsStore.Load().AssettoCorsaFolder);

        Directory.CreateDirectory(Path.Combine(ac, "content", "tracks"));
        cut.Find("#pc-ac-folder").Click();
        Assert.Equal(ac, _ctx.SettingsStore.Load().AssettoCorsaFolder);
        Assert.Empty(cut.FindAll("#pc-ac-folder-error"));
    }

    [Fact]
    public void Language_switch_changes_the_group_names()
    {
        var cut = Render();
        Assert.Contains("Głos", cut.Find(".settings-group[data-group='voice']").TextContent);

        _ctx.State.SetCulture(AppState.English);

        cut.WaitForAssertion(() => Assert.Contains("Voice", cut.Find(".settings-group[data-group='voice']").TextContent));
    }
}
