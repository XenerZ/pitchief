using Bunit;
using Microsoft.AspNetCore.Components;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.Supervisor.Updates;
using PitChief.Tests.Fakes;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class StartPageTests : IDisposable
{
    private static readonly LaunchRequest LmuSpike = new("LMU", "PitChief-Spike");

    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static SupervisorStatus Status(SupervisorState state, LaunchRequest? request = null, string? message = null, params string[] logTail)
        => new(state, request, message, logTail);

    [Fact]
    public void Shows_onboarding_when_install_missing()
    {
        var cut = _ctx.RenderWithServices<Start>();

        Assert.NotNull(cut.Find("#onboarding"));
        Assert.Empty(cut.FindAll("#start-button"));
    }

    [Fact]
    public void Start_button_disabled_until_game_and_profile_selected()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        Assert.True(cut.Find("#start-button").HasAttribute("disabled"));

        cut.Find("#game").Change("LMU");
        Assert.True(cut.Find("#start-button").HasAttribute("disabled"));

        cut.Find("#profile").Change("PitChief-Spike");
        Assert.False(cut.Find("#start-button").HasAttribute("disabled"));

        cut.Find("#start-button").Click();

        Assert.Equal([LmuSpike], _ctx.Supervisor.StartRequests);
        var saved = _ctx.SettingsStore.Load();
        Assert.Equal("LMU", saved.LastGameId);
        Assert.Equal("PitChief-Spike", saved.LastProfile);
    }

    [Fact]
    public void Preselects_last_game_and_profile()
    {
        _ctx.SaveSettings(new AppSettings { LastGameId = "LMU", LastProfile = "Wyścig liga" });
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Equal("LMU", cut.Find("#game option[selected]").GetAttribute("value"));
        Assert.Equal("Wyścig liga", cut.Find("#profile option[selected]").GetAttribute("value"));
        Assert.False(cut.Find("#start-button").HasAttribute("disabled"));
    }

    [Fact]
    public void Own_spotter_card_follows_the_crewchief_card()
    {
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        var html = cut.Markup;
        Assert.True(html.IndexOf("id=\"own-spotter-card\"", StringComparison.Ordinal) > html.IndexOf("id=\"status-orb\"", StringComparison.Ordinal));
        Assert.NotNull(cut.Find("#own-spotter-toggle"));
    }

    [Fact]
    public void Lists_all_games_and_profiles()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        var games = cut.FindAll("#game option").Select(o => o.GetAttribute("value")).Where(v => !string.IsNullOrEmpty(v));
        var profiles = cut.FindAll("#profile option").Select(o => o.GetAttribute("value")).Where(v => !string.IsNullOrEmpty(v));

        Assert.Equal(GameCatalog.All.Select(g => g.Id), games);
        Assert.Equal(["PitChief-Spike", "Wyścig liga"], profiles);
    }

    [Fact]
    public void Shows_take_over_button_when_foreign_running()
    {
        _ctx.SaveSettings(new AppSettings { LastGameId = "LMU", LastProfile = "PitChief-Spike" });
        _ctx.Supervisor.Status = Status(SupervisorState.ForeignRunning, message: CrewChiefSupervisor.ForeignRunningMessage);
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Contains("Działa poza PitChief", cut.Find("#status").TextContent);
        Assert.Empty(cut.FindAll("#start-button"));
        cut.Find("#take-over-button").Click();

        Assert.Contains("TakeOver", _ctx.Supervisor.Calls);
    }

    [Fact]
    public void Shows_stop_button_while_running_and_stops()
    {
        _ctx.Supervisor.Status = Status(SupervisorState.Running, LmuSpike);
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Contains("Działa", cut.Find("#status").TextContent);
        Assert.Equal("LMU", cut.Find("#game option[selected]").GetAttribute("value"));
        cut.Find("#stop-button").Click();

        Assert.Contains("Stop", _ctx.Supervisor.Calls);
    }

    [Fact]
    public async Task Rerenders_when_status_changes_on_another_thread()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();
        Assert.Contains("Zatrzymany", cut.Find("#status").TextContent);

        await Task.Run(() => _ctx.Supervisor.Raise(Status(SupervisorState.Hung, LmuSpike)));

        cut.WaitForAssertion(() => Assert.Contains("Zawieszony", cut.Find("#status").TextContent));
    }

    [Fact]
    public void Shows_update_banner_with_version()
    {
        _ctx.Activate();
        var changelog = new Uri("https://thecrewchief.org/changelog");
        _ctx.State.SetUpdate(new UpdateCheckResult(
            new UpdateInfo(new Version(4, 19, 5, 8), new Uri("https://example.test/cc.msi"), changelog, "Crew Chief", null),
            FeedReachable: true,
            SoundPackOutdated: false));

        var cut = _ctx.RenderWithServices<Start>();

        var banner = cut.Find("#update-banner");
        Assert.Contains("4.19.5.8", banner.TextContent);
        Assert.Equal(changelog.ToString(), cut.Find("#changelog-link").GetAttribute("href"));
        Assert.NotNull(cut.Find("#update-button"));
        Assert.Empty(cut.FindAll("#sound-pack-notice"));
    }

    [Theory]
    [InlineData(false)] // the user declined the UAC prompt
    [InlineData(true)]  // the elevated delete threw a Win32Exception other than ERROR_CANCELLED
    public void Shows_shortcut_notice_when_removal_fails_after_update(bool throws)
    {
        PrepareInstallableUpdate(replaceShortcuts: true);
        _ctx.DeleteElevated = _ => throws ? throw new System.ComponentModel.Win32Exception(5) : false;
        var cut = _ctx.RenderWithServices<Start>();
        Assert.Empty(cut.FindAll("#shortcut-message"));

        cut.Find("#update-button").Click();

        cut.WaitForAssertion(() => Assert.Contains("4.19.5.8", cut.Find("#update-message").TextContent));
        Assert.Single(_ctx.DeleteElevatedCalls);
        Assert.Contains("skrótów CrewChief", cut.Find("#shortcut-message").TextContent);
    }

    [Fact]
    public void Shows_no_shortcut_notice_when_removal_succeeds_after_update()
    {
        PrepareInstallableUpdate(replaceShortcuts: true);
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#update-button").Click();

        cut.WaitForAssertion(() => Assert.Contains("4.19.5.8", cut.Find("#update-message").TextContent));
        Assert.Single(_ctx.DeleteElevatedCalls);
        Assert.Empty(cut.FindAll("#shortcut-message"));
    }

    /// <summary>An update to 4.19.5.8 that installs successfully (MSI download stubbed, msiexec faked).</summary>
    private void PrepareInstallableUpdate(bool replaceShortcuts)
    {
        _ctx.SaveSettings(new AppSettings { ReplaceShortcuts = replaceShortcuts });
        _ctx.AddCrewChiefShortcut();
        _ctx.Http = new HttpClient(new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Bytes(new byte[1000]))));
        _ctx.ExeVersion = new Version(4, 19, 5, 8);
        _ctx.Activate();
        _ctx.State.SetUpdate(new UpdateCheckResult(
            new UpdateInfo(new Version(4, 19, 5, 8), new Uri("https://example.test/cc.msi"), null, "Crew Chief", null),
            FeedReachable: true,
            SoundPackOutdated: false));
    }

    [Fact]
    public void Shows_no_banner_when_feed_unreachable()
    {
        _ctx.Activate();
        _ctx.State.SetUpdate(new UpdateCheckResult(null, FeedReachable: false, SoundPackOutdated: false));

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Empty(cut.FindAll("#update-banner"));
        Assert.Empty(cut.FindAll(".error"));
    }

    private void SeedControllerData(Func<PitChief.Settings.Controllers.ControllerDataFile, PitChief.Settings.Controllers.ControllerDataFile> change)
    {
        var folder = Path.Combine(_ctx.ProfilesFolder, "ControllerData");
        Directory.CreateDirectory(folder);
        var file = new PitChief.Settings.Controllers.ControllerDataFile(System.Text.Json.Nodes.JsonNode.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Profiles", "ControllerData", "PitChief-Spike.json")))!.AsObject());
        File.WriteAllText(Path.Combine(folder, "PitChief-Spike.json"), change(file).ToJson().ToJsonString());
    }

    [Fact]
    public void Radio_test_is_offered_only_while_crewchief_runs()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        Assert.Empty(cut.FindAll("#radio-test"));
    }

    [Fact]
    public void Radio_test_presses_the_replay_key()
    {
        SeedControllerData(PitChief.Settings.Controllers.RadioTestBinding.EnsureBound);
        _ctx.Supervisor.Status = Status(SupervisorState.Running, LmuSpike);
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#radio-test").Click();

        Assert.Equal([PitChief.Settings.Controllers.RadioTestBinding.DefaultKey], _ctx.Keys.Pressed);
        Assert.Contains("radio check", cut.Find("#radio-test-message").TextContent);
    }

    [Fact]
    public void Radio_test_without_a_key_explains_instead_of_pressing()
    {
        SeedControllerData(f => f);   // the fixture has the action unbound
        _ctx.Supervisor.Status = Status(SupervisorState.Running, LmuSpike);
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#radio-test").Click();

        Assert.Empty(_ctx.Keys.Pressed);
        Assert.Contains("uruchom CrewChief ponownie", cut.Find("#radio-test-message").TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sound_pack_notice_shows_CrewChief_window()
    {
        _ctx.Supervisor.Status = Status(SupervisorState.Running, LmuSpike);
        _ctx.Activate();
        _ctx.State.SetUpdate(new UpdateCheckResult(null, FeedReachable: true, SoundPackOutdated: true));

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Contains("paczka dźwięków", cut.Find("#sound-pack-notice").TextContent, StringComparison.OrdinalIgnoreCase);
        cut.Find("#sound-pack-show-window").Click();

        Assert.Equal(["ShowWindow"], _ctx.Supervisor.Calls);
    }

    [Fact]
    public void Show_original_window_button_asks_supervisor()
    {
        _ctx.Supervisor.Status = Status(SupervisorState.Running, LmuSpike);
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#show-window-button").Click();

        Assert.Equal(["ShowWindow"], _ctx.Supervisor.Calls);
    }

    [Fact]
    public void Shows_log_tail_on_error()
    {
        _ctx.Supervisor.Status = Status(
            SupervisorState.Error, LmuSpike, "Gave up after 3 restarts", "12:00:01 Fatal error during start up", "12:00:02 Exiting");
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Contains("Błąd", cut.Find("#status").TextContent);
        var log = cut.Find("#log-tail");
        Assert.Contains("12:00:01 Fatal error during start up", log.TextContent);
        Assert.Contains("12:00:02 Exiting", log.TextContent);
        Assert.NotNull(cut.Find("#start-button"));
    }

    [Fact]
    public void Switching_language_changes_texts()
    {
        _ctx.SaveSettings(new AppSettings { LastGameId = "LMU", LastProfile = "PitChief-Spike" });
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(b =>
        {
            b.OpenComponent<Start>(0);
            b.CloseComponent();
        })));
        Assert.Equal("Uruchom", cut.Find("#start-button").TextContent.Trim());

        cut.Find("#lang-en").Click();

        cut.WaitForAssertion(() => Assert.Equal("Start", cut.Find("#start-button").TextContent.Trim()));
        Assert.Equal("en", _ctx.SettingsStore.Load().Language);
        Assert.Equal("en", System.Globalization.CultureInfo.DefaultThreadCurrentUICulture?.Name);

        cut.Find("#lang-pl").Click();
        cut.WaitForAssertion(() => Assert.Equal("Uruchom", cut.Find("#start-button").TextContent.Trim()));
    }

    [Fact]
    public async Task Shows_waiting_for_telemetry_info_instead_of_a_warning()
    {
        _ctx.SimHub.State = PitChief.Core.Race.SimSourceState.NoGame;   // SimHub answers, the game is in its menu
        _ctx.Supervisor.Status = Status(SupervisorState.Running, LmuSpike);
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();
        Assert.Empty(cut.FindAll("#waiting-telemetry"));

        await _ctx.StartBridgeAsync(new PitChief.Bridge.Spotter.CrewChiefSharedSnapshot(2, 40, 10, 0, [], false));
        for (var i = 0; i <= 16; i++)
        {
            await Task.Run(_ctx.Monitor.Poll);
            _ctx.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        cut.WaitForAssertion(() =>
        {
            var info = cut.Find("#waiting-telemetry");
            Assert.Contains("Czekam na dane gry z SimHub…", info.TextContent);
            Assert.Contains("info", info.ClassList);
            Assert.Empty(info.QuerySelectorAll("li")); // the checklist is on Diagnostics only
        });
    }

    [Fact]
    public async Task Start_is_disabled_and_refused_while_a_recording_is_replayed()
    {
        _ctx.SaveSettings(new AppSettings { LastGameId = "LMU", LastProfile = "PitChief-Spike" });
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();
        Assert.False(cut.Find("#start-button").HasAttribute("disabled"));

        _ctx.Bridge.Service.BeginReplay();
        try
        {
            Assert.Equal("Trwa odtwarzanie nagrania", await _ctx.Controller.LaunchAsync(LmuSpike, takeOver: false, CancellationToken.None));
            Assert.Equal("Trwa odtwarzanie nagrania", await _ctx.Controller.LaunchAsync(LmuSpike, takeOver: true, CancellationToken.None));
            Assert.Equal("Trwa odtwarzanie nagrania", await _ctx.Controller.RestartAsync(CancellationToken.None));
            Assert.DoesNotContain(_ctx.Supervisor.Calls, c => c is "Start" or "TakeOver" or "Restart");

            cut.Render(); // BeginReplay on the service directly raises no event; re-render to see the state
            Assert.True(cut.Find("#start-button").HasAttribute("disabled"));
            Assert.Equal("Trwa odtwarzanie nagrania", cut.Find("#replay-blocks-start").TextContent.Trim());
        }
        finally
        {
            _ctx.Bridge.Service.EndReplay();
        }

        Assert.Null(await _ctx.Controller.LaunchAsync(LmuSpike, takeOver: false, CancellationToken.None));
        Assert.Equal([LmuSpike], _ctx.Supervisor.StartRequests);
    }
}
