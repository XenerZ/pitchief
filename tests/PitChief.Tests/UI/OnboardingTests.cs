using Bunit;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class OnboardingTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public void Onboarding_rejects_folder_without_exe()
    {
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#cc-folder").Change(_ctx.CrewChiefFolder); // exists, but has no CrewChiefV4.exe
        cut.Find("#onboarding-save").Click();

        Assert.NotNull(cut.Find("#onboarding-error"));
        Assert.Null(_ctx.State.Install);
        Assert.Null(_ctx.SettingsStore.Load().CrewChiefFolder);
        Assert.Empty(_ctx.Supervisor.Calls);
    }

    [Fact]
    public void Browse_fills_the_folder_field()
    {
        _ctx.FolderPicker.NextResult = _ctx.CrewChiefFolder;
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#browse-button").Click();

        Assert.Equal(_ctx.CrewChiefFolder, cut.Find("#cc-folder").GetAttribute("value"));
    }

    [Fact]
    public void Onboarding_accepts_folder_with_exe_and_shows_start()
    {
        File.WriteAllText(Path.Combine(_ctx.CrewChiefFolder, "CrewChiefV4.exe"), "dummy");
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#cc-folder").Change(_ctx.CrewChiefFolder);
        cut.Find("#onboarding-save").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#start-button")));
        Assert.Equal(_ctx.CrewChiefFolder, _ctx.State.Install?.Folder);
        var saved = _ctx.SettingsStore.Load();
        Assert.Equal(_ctx.CrewChiefFolder, saved.CrewChiefFolder);
        Assert.False(saved.ReplaceShortcuts);
        Assert.Contains("Initialize", _ctx.Supervisor.Calls);
        Assert.Empty(_ctx.DeleteElevatedCalls);
    }

    [Fact]
    public void Onboarding_saves_shortcut_choice_and_replaces_shortcuts()
    {
        File.WriteAllText(Path.Combine(_ctx.CrewChiefFolder, "CrewChiefV4.exe"), "dummy");
        _ctx.AddCrewChiefShortcut();
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#cc-folder").Change(_ctx.CrewChiefFolder);
        cut.Find("#replace-shortcuts").Change(true);
        cut.Find("#onboarding-save").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#start-button")));
        Assert.True(_ctx.SettingsStore.Load().ReplaceShortcuts);
        Assert.Single(_ctx.DeleteElevatedCalls);
        Assert.True(File.Exists(Path.Combine(_ctx.Root, "Desktop", "PitChief.lnk")));
    }

    [Fact]
    public void Onboarding_keeps_CrewChief_shortcuts_when_PitChief_shortcuts_could_not_be_created()
    {
        File.WriteAllText(Path.Combine(_ctx.CrewChiefFolder, "CrewChiefV4.exe"), "dummy");
        _ctx.AddCrewChiefShortcut();
        _ctx.ShellLinks.CreateException = new IOException("disk full");
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#cc-folder").Change(_ctx.CrewChiefFolder);
        cut.Find("#replace-shortcuts").Change(true);
        cut.Find("#onboarding-save").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#start-button")));
        Assert.Empty(_ctx.DeleteElevatedCalls); // the user is never left without any icon
        Assert.True(File.Exists(Path.Combine(_ctx.ShortcutSearchFolder, "CrewChiefV4.lnk")));
        Assert.NotNull(cut.Find("#shortcut-message"));
    }

    [Fact]
    public void Onboarding_survives_shortcut_removal_failure()
    {
        File.WriteAllText(Path.Combine(_ctx.CrewChiefFolder, "CrewChiefV4.exe"), "dummy");
        _ctx.AddCrewChiefShortcut();
        _ctx.DeleteElevated = _ => throw new System.ComponentModel.Win32Exception(5); // access denied, not "cancelled"
        var cut = _ctx.RenderWithServices<Start>();

        cut.Find("#cc-folder").Change(_ctx.CrewChiefFolder);
        cut.Find("#replace-shortcuts").Change(true);
        cut.Find("#onboarding-save").Click();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#start-button")));
        Assert.NotNull(cut.Find("#shortcut-message"));
    }
}
