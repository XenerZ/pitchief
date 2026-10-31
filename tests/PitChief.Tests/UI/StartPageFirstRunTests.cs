using Bunit;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.Tests.Fakes;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The Start page on a normal install the first time: the one-time shortcut offer and a PC without profiles.</summary>
[Collection(UiCollection.Name)]
public sealed class StartPageFirstRunTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private string PitChiefDesktopShortcut => Path.Combine(_ctx.Root, "Desktop", "PitChief.lnk");

    private string CrewChiefShortcut => Path.Combine(_ctx.ShortcutSearchFolder, "CrewChiefV4.lnk");

    private void DeleteAllProfiles()
    {
        foreach (var file in Directory.GetFiles(_ctx.ProfilesFolder)) File.Delete(file);
    }

    private void AddProfile(string name)
        => File.WriteAllText(Path.Combine(_ctx.ProfilesFolder, name + ".json"), """{ "userSettings": {} }""");

    private static IEnumerable<string?> ProfileOptions(IRenderedComponent<Start> cut)
        => cut.FindAll("#profile option").Select(o => o.GetAttribute("value")).Where(v => !string.IsNullOrEmpty(v));

    // ---- R27: one-time shortcut offer on the Start page ----

    [Fact]
    public void Offers_to_replace_shortcuts_once_and_replaces_them_on_yes()
    {
        _ctx.AddCrewChiefShortcut();
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        Assert.Contains("Zastąpić skróty CrewChief skrótami PitChief?", cut.Find("#shortcuts-offer").TextContent);
        cut.Find("#shortcuts-yes").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#shortcuts-offer")));
        var saved = _ctx.SettingsStore.Load();
        Assert.True(saved.ShortcutsAsked);
        Assert.True(saved.ReplaceShortcuts);
        Assert.Single(_ctx.DeleteElevatedCalls);
        Assert.True(File.Exists(PitChiefDesktopShortcut));
        Assert.Empty(cut.FindAll("#shortcut-message"));

        // Asked once: a new Start page does not ask again.
        var again = _ctx.RenderWithServices<Start>();
        Assert.Empty(again.FindAll("#shortcuts-offer"));
    }

    [Fact]
    public void Declining_the_shortcut_offer_remembers_the_answer_and_changes_nothing()
    {
        _ctx.AddCrewChiefShortcut();
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#shortcuts-no").Click();

        Assert.Empty(cut.FindAll("#shortcuts-offer"));
        var saved = _ctx.SettingsStore.Load();
        Assert.True(saved.ShortcutsAsked);
        Assert.False(saved.ReplaceShortcuts);
        Assert.Empty(_ctx.DeleteElevatedCalls);
        Assert.False(File.Exists(PitChiefDesktopShortcut));
        Assert.True(File.Exists(CrewChiefShortcut));
        Assert.Empty(_ctx.RenderWithServices<Start>().FindAll("#shortcuts-offer"));
    }

    [Fact]
    public void Failed_replacement_from_the_offer_shows_the_shortcut_notice()
    {
        _ctx.AddCrewChiefShortcut();
        _ctx.DeleteElevated = _ => false; // UAC declined
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#shortcuts-yes").Click();

        cut.WaitForAssertion(() => Assert.Contains("skrótów CrewChief", cut.Find("#shortcut-message").TextContent));
        Assert.True(_ctx.SettingsStore.Load().ShortcutsAsked);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)] // chose replacement in onboarding before ShortcutsAsked existed
    public void No_shortcut_offer_once_answered(bool asked, bool replace)
    {
        _ctx.SaveSettings(new AppSettings { ShortcutsAsked = asked, ReplaceShortcuts = replace });
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Start>();

        Assert.Empty(cut.FindAll("#shortcuts-offer"));
    }

    [Fact]
    public void Onboarding_counts_as_the_shortcut_answer()
    {
        File.WriteAllText(Path.Combine(_ctx.CrewChiefFolder, "CrewChiefV4.exe"), "dummy");
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#cc-folder").Change(_ctx.CrewChiefFolder);
        cut.Find("#onboarding-save").Click(); // replacement left unticked

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#start-button")));
        Assert.True(_ctx.SettingsStore.Load().ShortcutsAsked);
        Assert.Empty(cut.FindAll("#shortcuts-offer"));
    }

    // ---- R27: a PC where CrewChief has never run ----

    [Fact]
    public void Without_profiles_offers_to_run_CrewChief_once_plainly()
    {
        DeleteAllProfiles();
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();

        Assert.Contains(
            "Brak profili CrewChief. Uruchom CrewChief raz, aby je utworzył.", cut.Find("#no-profiles").TextContent);
        cut.Find("#run-crewchief-once").Click();

        var (exe, arguments) = Assert.Single(_ctx.ProcessHost.Started);
        Assert.Equal(_ctx.Install.Paths.ExePath, exe);
        Assert.Equal(string.Empty, arguments); // no -profile, no -game: CrewChief's own window, visible
        Assert.DoesNotContain(_ctx.Supervisor.Calls, c => c is "Start" or "TakeOver");
    }

    [Fact]
    public async Task Run_CrewChief_once_does_not_start_a_second_instance()
    {
        _ctx.ProcessHost.Running = new FakeRunningProcess();
        _ctx.Activate();

        await _ctx.Controller.RunCrewChiefOnceAsync(CancellationToken.None);

        Assert.Empty(_ctx.ProcessHost.Started);
    }

    [Fact]
    public void Profiles_are_reloaded_when_the_main_window_is_activated()
    {
        DeleteAllProfiles();
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();
        Assert.Empty(ProfileOptions(cut));

        AddProfile("Nowy");
        _ctx.Activation.RaiseActivated();

        cut.WaitForAssertion(() => Assert.Equal(["Nowy"], ProfileOptions(cut)));
        Assert.Empty(cut.FindAll("#no-profiles"));
    }

    [Fact]
    public void Profiles_are_reloaded_when_the_Start_page_is_shown_again()
    {
        _ctx.Activate();
        var first = _ctx.RenderWithServices<Start>();
        Assert.DoesNotContain("Nowy", ProfileOptions(first));
        first.Dispose();

        AddProfile("Nowy");
        var second = _ctx.RenderWithServices<Start>();

        Assert.Contains("Nowy", ProfileOptions(second));
    }

    [Fact]
    public void Starting_with_a_profile_that_no_longer_exists_says_so_and_does_not_start()
    {
        _ctx.SaveSettings(new AppSettings { LastGameId = "LMU", LastProfile = "Wyścig liga", ShortcutsAsked = true });
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Start>();
        File.Delete(Path.Combine(_ctx.ProfilesFolder, "Wyścig liga.json"));

        cut.Find("#start-button").Click();

        Assert.Contains("Profil „Wyścig liga” nie istnieje", cut.Find("#profile-missing").TextContent);
        Assert.Empty(_ctx.Supervisor.StartRequests);
        Assert.Empty(cut.FindAll(".error"));
        Assert.DoesNotContain("Wyścig liga", ProfileOptions(cut));
    }
}
