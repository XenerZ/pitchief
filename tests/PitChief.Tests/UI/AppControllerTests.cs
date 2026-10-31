using System.ComponentModel;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.Supervisor.Updates;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class AppControllerTests : IDisposable
{
    private static readonly Version New = new(4, 19, 5, 8);

    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static UpdateInfo NewRelease() => new(New, new Uri("https://example.test/cc.msi"), null, "Crew Chief", null);

    [Fact]
    public async Task Startup_without_install_leaves_state_empty()
    {
        await _ctx.Controller.StartupAsync(CancellationToken.None);

        Assert.Null(_ctx.State.Install);
        Assert.Null(_ctx.State.Supervisor);
    }

    [Fact]
    public async Task Activate_attaches_supervisor_and_checks_updates_quietly()
    {
        await _ctx.Controller.ActivateAsync(_ctx.Install, CancellationToken.None);
        await _ctx.Controller.UpdateCheck;

        Assert.Same(_ctx.Supervisor, _ctx.State.Supervisor);
        Assert.Equal(["Initialize"], _ctx.Supervisor.Calls);
        Assert.NotNull(_ctx.State.Update);
        Assert.False(_ctx.State.Update.FeedReachable); // stub feed answers 404: no banner, no error
        Assert.Null(_ctx.State.Update.Available);
    }

    [Fact]
    public async Task Startup_applies_saved_language()
    {
        _ctx.SaveSettings(new AppSettings { Language = "en" });

        await _ctx.Controller.StartupAsync(CancellationToken.None);

        Assert.Equal("en", _ctx.State.Culture.Name);
        Assert.Equal("en", System.Globalization.CultureInfo.DefaultThreadCurrentUICulture?.Name);
    }

    [Fact]
    public async Task Successful_update_removes_recreated_CrewChief_shortcuts_when_enabled()
    {
        _ctx.SaveSettings(new AppSettings { ReplaceShortcuts = true });
        _ctx.AddCrewChiefShortcut();
        _ctx.Http = new HttpClient(new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Bytes(new byte[1000]))));
        _ctx.ExeVersion = New;
        _ctx.Activate();
        _ctx.State.SetUpdate(new UpdateCheckResult(NewRelease(), true, false));

        var result = await _ctx.Controller.InstallUpdateAsync(null, CancellationToken.None);

        Assert.Equal(UpdateOutcome.Installed, result.Update.Outcome);
        Assert.Single(_ctx.DeleteElevatedCalls);
        Assert.True(result.ShortcutsReplaced);
        Assert.Equal(New, _ctx.State.Install?.Version);
        Assert.Null(_ctx.State.Update?.Available);
    }

    [Fact]
    public async Task Successful_update_keeps_shortcuts_when_disabled()
    {
        _ctx.AddCrewChiefShortcut();
        _ctx.Http = new HttpClient(new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Bytes(new byte[1000]))));
        _ctx.ExeVersion = New;
        _ctx.Activate();
        _ctx.State.SetUpdate(new UpdateCheckResult(NewRelease(), true, false));

        var result = await _ctx.Controller.InstallUpdateAsync(null, CancellationToken.None);

        Assert.Equal(UpdateOutcome.Installed, result.Update.Outcome);
        Assert.True(result.ShortcutsReplaced); // nothing was asked for, so nothing failed
        Assert.Empty(_ctx.DeleteElevatedCalls);
    }

    [Theory]
    [InlineData(false)] // the user declined the UAC prompt
    [InlineData(true)]  // the elevated delete threw a Win32Exception other than ERROR_CANCELLED
    public async Task Successful_update_reports_shortcut_removal_failure(bool throws)
    {
        _ctx.SaveSettings(new AppSettings { ReplaceShortcuts = true });
        _ctx.AddCrewChiefShortcut();
        _ctx.DeleteElevated = _ => throws ? throw new Win32Exception(5) : false;
        _ctx.Http = new HttpClient(new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Bytes(new byte[1000]))));
        _ctx.ExeVersion = New;
        _ctx.Activate();
        _ctx.State.SetUpdate(new UpdateCheckResult(NewRelease(), true, false));

        var result = await _ctx.Controller.InstallUpdateAsync(null, CancellationToken.None);

        Assert.Equal(UpdateOutcome.Installed, result.Update.Outcome);
        Assert.Single(_ctx.DeleteElevatedCalls);
        Assert.False(result.ShortcutsReplaced);
    }

    [Fact]
    public async Task Shortcut_removal_error_is_reported_not_thrown()
    {
        _ctx.AddCrewChiefShortcut();
        _ctx.DeleteElevated = _ => throw new Win32Exception(5);
        _ctx.Activate();

        var removed = await _ctx.Controller.Shortcuts.RemoveCrewChiefShortcutsAsync();

        Assert.False(removed);
    }

    [Fact]
    public async Task Failed_update_keeps_banner_and_shortcuts()
    {
        _ctx.SaveSettings(new AppSettings { ReplaceShortcuts = true });
        _ctx.AddCrewChiefShortcut();
        _ctx.Supervisor.Status = new SupervisorStatus(SupervisorState.ForeignRunning, null, null, []);
        _ctx.Activate();
        _ctx.State.SetUpdate(new UpdateCheckResult(NewRelease(), true, false));

        var result = await _ctx.Controller.InstallUpdateAsync(null, CancellationToken.None);

        Assert.Equal(UpdateOutcome.Failed, result.Update.Outcome);
        Assert.Empty(_ctx.DeleteElevatedCalls);
        Assert.NotNull(_ctx.State.Update?.Available);
    }
}
