using System.Text.Json.Nodes;
using AngleSharp.Dom;
using Bunit;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Settings.Apply;
using PitChief.Supervisor;
using PitChief.UI;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The settings page: CrewChief settings from the embedded schema, edited into a draft and applied.</summary>
[Collection(UiCollection.Name)]
public sealed class SettingsPageTests : IDisposable
{
    private const string Profile = "PitChief-Spike";
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private string ProfilePath => Path.Combine(_ctx.ProfilesFolder, Profile + ".json");

    private SettingsSession Session => (SettingsSession)_ctx.Services.GetService(typeof(SettingsSession))!;

    private IRenderedComponent<SettingsPage> Render(string? game = "ASSETTO_64BIT")
    {
        _ctx.SaveSettings(new AppSettings { LastGameId = game, LastProfile = Profile });
        _ctx.Activate();
        return _ctx.RenderWithServices<SettingsPage>();
    }

    private static IElement Row(IRenderedComponent<SettingsPage> cut, string key) => cut.Find($".setting-row[data-key='{key}']");

    private static void OpenGroup(IRenderedComponent<SettingsPage> cut, string group)
        => cut.Find($".settings-group[data-group='{group}']").Click();

    private static string ApplyText(IRenderedComponent<SettingsPage> cut) => cut.Find("#settings-apply").TextContent.Trim();

    [Fact]
    public void Game_filter_shows_game_and_common_settings_only()
    {
        var cut = Render("ACC");
        OpenGroup(cut, "games");

        Assert.NotEmpty(cut.FindAll(".setting-row[data-key='acc_launch_exe']"));
        Assert.Empty(cut.FindAll(".setting-row[data-key='rf2_launch_exe']"));

        cut.Find("#settings-game").Change("RF2");
        Assert.NotEmpty(cut.FindAll(".setting-row[data-key='rf2_launch_exe']"));
        Assert.Empty(cut.FindAll(".setting-row[data-key='acc_launch_exe']"));
    }

    [Theory]
    [InlineData("synteza mowy dla")]
    [InlineData("Text-to-speech for names")]
    [InlineData("tts_setting")]
    public void Search_matches_polish_label_english_label_and_key(string query)
    {
        var cut = Render();
        cut.Find("#settings-search").Input(query);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".setting-row[data-key='tts_setting_listprop']")));
        Assert.Empty(cut.FindAll(".setting-row[data-key='enable_spotter']"));
    }

    [Fact]
    public void Core_first_advanced_collapsed()
    {
        var cut = Render();
        OpenGroup(cut, "spotter");

        Assert.Null(Row(cut, "enable_spotter").Closest("details.advanced"));
        Assert.NotNull(Row(cut, "spotter_hold_repeat_frequency").Closest("details.advanced"));
        Assert.False(cut.Find("details.advanced").HasAttribute("open"));
    }

    [Fact]
    public void Editing_updates_apply_counter_and_changed_badge()
    {
        var cut = Render();
        OpenGroup(cut, "spotter");
        Assert.Equal("Zastosuj (0)", ApplyText(cut));

        Row(cut, "enable_spotter").QuerySelector("input[type=checkbox]")!.Change(false);

        Assert.Equal("Zastosuj (1)", ApplyText(cut));
        Assert.NotNull(Row(cut, "enable_spotter").QuerySelector(".changed-badge"));
        Assert.Equal("1", cut.Find(".settings-group[data-group='spotter'] .count").TextContent.Trim());
    }

    [Fact]
    public void Reset_default_and_discard()
    {
        File.WriteAllText(ProfilePath, """{ "userSettings": { "spotter_clear_delay": 300 } }""");
        var cut = Render();
        OpenGroup(cut, "spotter");

        Row(cut, "spotter_clear_delay").QuerySelector(".reset-default")!.Click();
        Assert.Equal("Zastosuj (1)", ApplyText(cut));
        Assert.Null(Row(cut, "spotter_clear_delay").QuerySelector(".changed-badge"));

        cut.Find("#settings-discard").Click();
        Assert.Equal("Zastosuj (0)", ApplyText(cut));
        Assert.NotNull(Row(cut, "spotter_clear_delay").QuerySelector(".changed-badge"));
    }

    [Fact]
    public void Invalid_number_shows_message_and_does_not_count()
    {
        var cut = Render();
        OpenGroup(cut, "spotter");

        Row(cut, "spotter_clear_delay").QuerySelector("input.number")!.Change("abc");

        Assert.NotNull(Row(cut, "spotter_clear_delay").QuerySelector(".setting-error"));
        Assert.Equal("Zastosuj (0)", ApplyText(cut));

        Row(cut, "spotter_clear_delay").QuerySelector("input.number")!.Change("200");
        Assert.Null(Row(cut, "spotter_clear_delay").QuerySelector(".setting-error"));
        Assert.Equal("Zastosuj (1)", ApplyText(cut));
    }

    [Fact]
    public void Managed_setting_is_read_only_with_note()
    {
        var cut = Render();
        cut.Find("#settings-search").Input("enable_shared_memory");

        cut.WaitForAssertion(() => Assert.NotNull(Row(cut, "enable_shared_memory").QuerySelector(".managed-note")));
        Assert.True(Row(cut, "enable_shared_memory").QuerySelector("input")!.HasAttribute("disabled"));
    }

    [Fact]
    public void On_track_apply_asks_now_or_in_pit()
    {
        var cut = Render();
        _ctx.Supervisor.Raise(new SupervisorStatus(SupervisorState.Running, new LaunchRequest("ASSETTO_64BIT", Profile), null, []));
        _ctx.RaceStream.Publish(new RaceState(null, FuelEstimate.None, _ctx.Clock.UtcNow, null, true) { Player = new PitChief.Core.Race.PlayerTelemetry { InPitLane = false } });
        OpenGroup(cut, "spotter");
        Row(cut, "enable_spotter").QuerySelector("input[type=checkbox]")!.Change(false);

        cut.Find("#settings-apply").Click();
        cut.WaitForAssertion(() => cut.Find("#apply-when"));

        cut.Find("#apply-in-pit").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#apply-when")));
        Assert.Equal(ApplyState.Pending, Session.Coordinator.State);
        Assert.DoesNotContain("enable_spotter", File.ReadAllText(ProfilePath));
    }

    [Fact]
    public void Apply_off_track_writes_the_profile()
    {
        var cut = Render();
        OpenGroup(cut, "spotter");
        Row(cut, "enable_spotter").QuerySelector("input[type=checkbox]")!.Change(false);

        cut.Find("#settings-apply").Click();

        cut.WaitForAssertion(() => Assert.Equal("Zastosuj (0)", ApplyText(cut)));
        Assert.False((bool)JsonNode.Parse(File.ReadAllText(ProfilePath))!["userSettings"]!["enable_spotter"]!);
    }

    [Fact]
    public void Undo_button_puts_back_the_last_applied_profile()
    {
        File.WriteAllText(ProfilePath, """{ "userSettings": { "enable_spotter": true } }""");
        var cut = Render();
        Assert.True(cut.Find("#settings-undo").HasAttribute("disabled"));
        OpenGroup(cut, "spotter");
        Row(cut, "enable_spotter").QuerySelector("input[type=checkbox]")!.Change(false);
        cut.Find("#settings-apply").Click();
        cut.WaitForAssertion(() => Assert.False(cut.Find("#settings-undo").HasAttribute("disabled")));
        _ctx.Clock.Advance(TimeSpan.FromSeconds(1));

        cut.Find("#settings-undo").Click();

        cut.WaitForAssertion(() => Assert.True((bool)JsonNode.Parse(File.ReadAllText(ProfilePath))!["userSettings"]!["enable_spotter"]!));
        cut.WaitForAssertion(() => Assert.True(cut.Find("#settings-undo").HasAttribute("disabled")));
    }

    [Theory]
    [InlineData(SupervisorState.Hung)]
    [InlineData(SupervisorState.Starting)]
    [InlineData(SupervisorState.Error)]
    public void Profile_crewchief_uses_cannot_be_renamed_or_deleted_in_any_state(SupervisorState state)
    {
        var cut = Render();
        _ctx.Supervisor.Raise(new SupervisorStatus(state, new LaunchRequest("ASSETTO_64BIT", Profile), null, []));

        cut.WaitForAssertion(() => Assert.True(cut.Find("#profile-rename").HasAttribute("disabled")));
        Assert.True(cut.Find("#profile-delete").HasAttribute("disabled"));
        Assert.Throws<PitChief.Settings.Profiles.ProfileInUseException>(() => Session.Profiles.Rename(Profile, "Inna"));
    }

    [Fact]
    public void Corrupt_profile_cannot_be_restored_while_crewchief_uses_it()
    {
        var backups = Path.Combine(_ctx.Root, "backups", "profiles", Profile);
        Directory.CreateDirectory(backups);
        File.WriteAllText(Path.Combine(backups, "20260101-000000-000.json"), """{ "userSettings": {} }""");
        File.WriteAllText(ProfilePath, "{ broken");
        var cut = Render();
        _ctx.Supervisor.Raise(new SupervisorStatus(SupervisorState.Running, new LaunchRequest("ASSETTO_64BIT", Profile), null, []));

        cut.WaitForAssertion(() => Assert.True(cut.Find("#profile-restore").HasAttribute("disabled")));
    }

    [Fact]
    public void Unknown_keys_appear_in_new_group()
    {
        File.WriteAllText(ProfilePath, """{ "userSettings": { "brand_new_key": true, "#brand_new_key": "Something new" } }""");
        var cut = Render();

        OpenGroup(cut, "new");

        Assert.Contains("Something new", Row(cut, "brand_new_key").TextContent);
    }

    [Fact]
    public void Voice_group_shows_the_voice_section()
    {
        var cut = Render();

        OpenGroup(cut, "voice");

        Assert.NotNull(cut.Find("#voice-own-spotter"));
        Assert.Contains("Głos", cut.Find(".settings-group[data-group='voice']").TextContent);
    }

    [Fact]
    public void Language_switch_changes_labels()
    {
        var cut = Render();
        OpenGroup(cut, "spotter");
        Assert.Contains("Spotter włączony na start", Row(cut, "enable_spotter").TextContent);

        _ctx.State.SetCulture(AppState.English);

        cut.WaitForAssertion(() => Assert.Contains("Spotter on at start", Row(cut, "enable_spotter").TextContent));
    }

    [Fact]
    public void Corrupt_profile_shows_message_and_restores_latest_backup()
    {
        var backups = Path.Combine(_ctx.Root, "backups", "profiles", Profile);
        Directory.CreateDirectory(backups);
        File.WriteAllText(Path.Combine(backups, "20260101-000000-000.json"), """{ "userSettings": { "enable_spotter": false } }""");
        File.WriteAllText(ProfilePath, "{ broken");
        var cut = Render();

        cut.Find("#profile-corrupt");
        Assert.Empty(cut.FindAll(".setting-row"));

        cut.Find("#profile-restore").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#profile-corrupt")));
        Assert.False((bool)JsonNode.Parse(File.ReadAllText(ProfilePath))!["userSettings"]!["enable_spotter"]!);
    }

    [Fact]
    public void Missing_exe_config_shows_hint_and_uses_schema_defaults()
    {
        var cut = Render();
        cut.Find("#settings-no-defaults");
        OpenGroup(cut, "spotter");
        Assert.True(Row(cut, "enable_spotter").QuerySelector("input[type=checkbox]")!.HasAttribute("checked"));
    }

    [Fact]
    public void Editing_is_locked_while_applying()
    {
        var gate = new TaskCompletionSource();
        _ctx.Supervisor.StopGate = gate.Task;
        var cut = Render();
        _ctx.Supervisor.Raise(new SupervisorStatus(SupervisorState.Running, new LaunchRequest("ASSETTO_64BIT", Profile), null, []));
        OpenGroup(cut, "spotter");
        Row(cut, "enable_spotter").QuerySelector("input[type=checkbox]")!.Change(false);

        cut.Find("#settings-apply").Click();

        cut.WaitForAssertion(() => Assert.True(cut.Find("fieldset.settings-body").HasAttribute("disabled")));
        gate.SetResult();
        cut.WaitForAssertion(() => Assert.False(cut.Find("fieldset.settings-body").HasAttribute("disabled")));
    }

    [Fact]
    public void Changing_profile_with_changes_asks_first()
    {
        var cut = Render();
        OpenGroup(cut, "spotter");
        Row(cut, "enable_spotter").QuerySelector("input[type=checkbox]")!.Change(false);

        cut.Find("#settings-profile").Change("Wyścig liga");

        cut.Find("#discard-confirm");
        Assert.Equal(Profile, Session.Coordinator.Draft!.Profile);
        cut.Find("#discard-yes").Click();
        cut.WaitForAssertion(() => Assert.Equal("Wyścig liga", Session.Coordinator.Draft!.Profile));
        Assert.Equal("Zastosuj (0)", ApplyText(cut));
    }
}
