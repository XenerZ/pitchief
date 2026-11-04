using System.Text.Json.Nodes;
using Bunit;
using PitChief.Core;
using PitChief.Core.Input;
using PitChief.Supervisor;
using PitChief.UI;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The settings page's profile menu, button bindings, PitChief section and the Start page's default profile.</summary>
[Collection(UiCollection.Name)]
public sealed class SettingsExtrasTests : IDisposable
{
    private const string Profile = "PitChief-Spike";
    private const string Keyboard = "6f1d2b61-d5a0-11cf-bfc7-444553540000";
    private readonly UiTestContext _ctx = new();

    public SettingsExtrasTests()
    {
        var folder = Path.Combine(_ctx.ProfilesFolder, "ControllerData");
        Directory.CreateDirectory(folder);
        File.Copy(SchemaFixturesPath("Profiles/ControllerData/Assetto.json"), Path.Combine(folder, Profile + ".json"));
        File.Copy(SchemaFixturesPath("Profiles/defaultSettings.json"), Path.Combine(_ctx.ProfilesFolder, "defaultSettings.json"));
    }

    public void Dispose() => _ctx.Dispose();

    private static string SchemaFixturesPath(string relative) => Path.Combine(AppContext.BaseDirectory, "Fixtures", relative);

    private SettingsSession Session => (SettingsSession)_ctx.Services.GetService(typeof(SettingsSession))!;

    private IRenderedComponent<SettingsPage> Render()
    {
        _ctx.SaveSettings(_ctx.SettingsStore.Load() with { LastGameId = "ASSETTO_64BIT", LastProfile = Profile });
        _ctx.Activate();
        return _ctx.RenderWithServices<SettingsPage>();
    }

    private static string ApplyText(IRenderedComponent<SettingsPage> cut) => cut.Find("#settings-apply").TextContent.Trim();

    private static void OpenButtons(IRenderedComponent<SettingsPage> cut) => cut.Find(".settings-group[data-group='buttons']").Click();

    private static void NameDialog(IRenderedComponent<SettingsPage> cut, string name)
    {
        cut.Find("#profile-name-input").Change(name);
        cut.Find("#profile-name-ok").Click();
    }

    [Fact]
    public void New_profile_appears_in_list_and_is_selected()
    {
        var cut = Render();

        cut.Find("#profile-new").Click();
        NameDialog(cut, "Liga 2026");

        cut.WaitForAssertion(() => Assert.Equal("Liga 2026", cut.Find("#settings-profile option[selected]").GetAttribute("value")));
        Assert.True(File.Exists(Path.Combine(_ctx.ProfilesFolder, "Liga 2026.json")));
        Assert.Equal("Liga 2026", Session.Coordinator.Draft!.Profile);
    }

    [Fact]
    public void Delete_of_running_profile_is_disabled()
    {
        var cut = Render();
        _ctx.Supervisor.Raise(new SupervisorStatus(SupervisorState.Running, new LaunchRequest("ASSETTO_64BIT", Profile), null, []));

        cut.WaitForAssertion(() => Assert.True(cut.Find("#profile-delete").HasAttribute("disabled")));
        Assert.True(cut.Find("#profile-rename").HasAttribute("disabled"));
    }

    [Fact]
    public void Delete_asks_then_removes_the_profile()
    {
        var cut = Render();

        cut.Find("#profile-delete").Click();
        cut.Find("#profile-delete-yes").Click();

        cut.WaitForAssertion(() => Assert.False(File.Exists(Path.Combine(_ctx.ProfilesFolder, Profile + ".json"))));
        Assert.DoesNotContain(cut.FindAll("#settings-profile option"), o => o.GetAttribute("value") == Profile);
    }

    [Fact]
    public void Rename_with_duplicate_name_shows_error()
    {
        var cut = Render();

        cut.Find("#profile-rename").Click();
        NameDialog(cut, "wyścig LIGA");

        cut.WaitForAssertion(() => cut.Find("#profile-name-error"));
        Assert.True(File.Exists(Path.Combine(_ctx.ProfilesFolder, Profile + ".json")));
    }

    [Fact]
    public void Set_default_for_game_is_saved()
    {
        var cut = Render();

        cut.Find("#profile-set-default").Click();

        Assert.Equal(Profile, _ctx.SettingsStore.Load().DefaultProfiles["ASSETTO_64BIT"]);
    }

    [Fact]
    public void Assign_button_captures_press_and_counts_as_change()
    {
        _ctx.Buttons.Presses.Enqueue(new ButtonPress("aaaaaaaa-0000-0000-0000-000000000001", "Driving: Wheel", 22, 7, false, 0));
        var cut = Render();
        OpenButtons(cut);

        cut.Find(".binding-row[data-action='talk_to_crew_chief'] .assign").Click();

        cut.WaitForAssertion(() => Assert.Contains("Driving: Wheel", cut.Find(".binding-row[data-action='talk_to_crew_chief']").TextContent));
        Assert.Equal("Zastosuj (1)", ApplyText(cut));
        Assert.Empty(cut.FindAll("#button-capture"));
    }

    [Fact]
    public void Capture_timeout_and_cancel_leave_binding_unchanged()
    {
        var cut = Render();
        OpenButtons(cut);

        cut.Find(".binding-row[data-action='talk_to_crew_chief'] .assign").Click(); // nothing queued: timeout
        cut.WaitForAssertion(() => cut.Find("#capture-timeout"));
        cut.Find("#capture-close").Click();

        _ctx.Buttons.Block = true;
        cut.Find(".binding-row[data-action='talk_to_crew_chief'] .assign").Click();
        cut.WaitForAssertion(() => cut.Find("#capture-cancel"));
        cut.Find("#capture-cancel").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#button-capture")));
        Assert.Equal("Zastosuj (0)", ApplyText(cut));
    }

    [Fact]
    public void Conflict_asks_to_move()
    {
        var press = new ButtonPress("aaaaaaaa-0000-0000-0000-000000000001", "Driving: Wheel", 22, 7, false, 0);
        _ctx.Buttons.Presses.Enqueue(press);
        _ctx.Buttons.Presses.Enqueue(press);
        var cut = Render();
        OpenButtons(cut);
        cut.Find(".binding-row[data-action='toggle_mute'] .assign").Click();
        cut.WaitForAssertion(() => Assert.Equal("Zastosuj (1)", ApplyText(cut)));

        cut.Find(".binding-row[data-action='talk_to_crew_chief'] .assign").Click();
        cut.WaitForAssertion(() => cut.Find("#capture-move"));
        cut.Find("#capture-move").Click();

        cut.WaitForAssertion(() => Assert.Contains("Driving: Wheel", cut.Find(".binding-row[data-action='talk_to_crew_chief']").TextContent));
        Assert.DoesNotContain("Driving: Wheel", cut.Find(".binding-row[data-action='toggle_mute']").TextContent);
        Assert.Equal("Zastosuj (2)", ApplyText(cut));
    }

    [Fact]
    public void Unavailable_actions_are_collapsed()
    {
        var cut = Render();
        OpenButtons(cut);

        Assert.Null(cut.Find(".binding-row[data-action='talk_to_crew_chief']").Closest("details.unavailable"));
        Assert.NotNull(cut.Find(".binding-row[data-action='HOWS_MY_AERO']").Closest("details.unavailable"));
    }

    [Fact]
    public void Clear_removes_an_assignment_on_apply()
    {
        var file = Path.Combine(_ctx.ProfilesFolder, "ControllerData", Profile + ".json");
        File.Copy(SchemaFixturesPath("Profiles/ControllerData/PitChief-Spike.json"), file, overwrite: true);
        var cut = Render();
        OpenButtons(cut);
        Assert.Contains("47", cut.Find(".binding-row[data-action='talk_to_crew_chief']").TextContent);

        cut.Find(".binding-row[data-action='talk_to_crew_chief'] .clear").Click();
        cut.Find("#settings-apply").Click();

        cut.WaitForAssertion(() => Assert.Equal("Zastosuj (0)", ApplyText(cut)));
        var talk = JsonNode.Parse(File.ReadAllText(file))!["buttonAssignments"]!.AsArray()
            .Single(a => (string)a!["action"]! == "talk_to_crew_chief")!;
        Assert.Equal(-1, (int)talk["buttonIndex"]!);
        Assert.Equal("", (string)talk["deviceGuid"]!);
    }

    [Fact]
    public void PitChief_section_saves_immediately_and_validates_the_simhub_address()
    {
        var cut = Render();
        cut.Find(".settings-group[data-group='pitchief']").Click();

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
    public void Crewchief_folder_without_exe_is_rejected()
    {
        var cut = Render();
        cut.Find(".settings-group[data-group='pitchief']").Click();
        var empty = Path.Combine(_ctx.Root, "empty");
        Directory.CreateDirectory(empty);
        _ctx.FolderPicker.NextResult = empty;

        cut.Find("#pc-folder").Click();

        cut.Find("#pc-folder-error");
        Assert.Null(_ctx.SettingsStore.Load().CrewChiefFolder);

        File.WriteAllText(Path.Combine(empty, "CrewChiefV4.exe"), "");
        cut.Find("#pc-folder").Click();
        Assert.Equal(empty, _ctx.SettingsStore.Load().CrewChiefFolder);
    }

    [Fact]
    public void Ac_folder_setting_rejects_a_folder_without_tracks()
    {
        var cut = Render();
        cut.Find(".settings-group[data-group='pitchief']").Click();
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
    public void Start_page_picks_default_profile_when_game_changes()
    {
        _ctx.SaveSettings(new AppSettings { DefaultProfiles = new Dictionary<string, string> { ["LMU"] = "Wyścig liga" } });
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#game").Change("LMU");

        Assert.Equal("Wyścig liga", cut.Find("#profile option[selected]").GetAttribute("value"));
    }
}
