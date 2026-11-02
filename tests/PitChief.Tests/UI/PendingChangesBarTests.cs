using System.Text.Json.Nodes;
using Bunit;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core;
using PitChief.Settings.Apply;
using PitChief.Supervisor;
using PitChief.Tests.Fakes;
using PitChief.UI;
using PitChief.UI.Components;
using PitChief.UI.Layout;

namespace PitChief.Tests.UI;

/// <summary>The "pending changes" bar: visible on every page while an apply waits for the pits or after a failure.</summary>
[Collection(UiCollection.Name)]
public sealed class PendingChangesBarTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private SettingsSession Session => _ctx.Services.GetService(typeof(SettingsSession)) as SettingsSession
        ?? throw new InvalidOperationException("SettingsSession is not registered");

    private string ProfilePath => Path.Combine(_ctx.ProfilesFolder, "PitChief-Spike.json");

    private async Task PendingWithThreeChangesAsync()
    {
        _ctx.Activate();
        _ctx.Supervisor.Raise(new SupervisorStatus(SupervisorState.Running, new LaunchRequest("ASSETTO_64BIT", "PitChief-Spike"), null, []));
        _ctx.RaceStream.Publish(new RaceState(null, FuelEstimate.None, _ctx.Clock.UtcNow, null, true) { Player = new PitChief.Core.Race.PlayerTelemetry { InPitLane = false } });

        var draft = Session.OpenProfile("PitChief-Spike");
        draft.SetText("spotter_clear_delay", "300", AppState.Polish);
        draft.SetText("enable_spotter", "false", AppState.Polish);
        draft.SetText("chief_name", "Mike", AppState.Polish);
        await Session.Coordinator.RequestApplyAsync();
        Assert.Equal(ApplyState.AskWhen, Session.Coordinator.State);
        Session.Coordinator.ApplyInPit();
    }

    [Fact]
    public async Task Pending_bar_shows_count_and_apply_now_writes_the_profile()
    {
        await PendingWithThreeChangesAsync();
        var cut = _ctx.RenderWithServices<PendingChangesBar>();

        cut.WaitForAssertion(() => Assert.Contains("3", cut.Find("#pending-changes").TextContent));
        cut.Find("#pending-apply-now").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#pending-changes")));
        var saved = JsonNode.Parse(File.ReadAllText(ProfilePath))!["userSettings"]!;
        Assert.Equal("Mike", (string)saved["chief_name"]!);
    }

    [Fact]
    public async Task Cancel_hides_the_bar_and_keeps_the_draft()
    {
        await PendingWithThreeChangesAsync();
        var cut = _ctx.RenderWithServices<PendingChangesBar>();

        cut.Find("#pending-cancel").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#pending-changes")));
        Assert.Equal(3, Session.Coordinator.Draft!.Count);
    }

    [Theory]
    [InlineData(SupervisorState.Stopped, CrewChiefRunState.Stopped)]
    [InlineData(SupervisorState.Running, CrewChiefRunState.Running)]
    [InlineData(SupervisorState.Error, CrewChiefRunState.Busy)]
    [InlineData(SupervisorState.Hung, CrewChiefRunState.Busy)]
    [InlineData(SupervisorState.Starting, CrewChiefRunState.Busy)]
    [InlineData(SupervisorState.ForeignRunning, CrewChiefRunState.Busy)]
    public void Supervisor_states_map_to_apply_states(SupervisorState state, CrewChiefRunState expected)
    {
        _ctx.Activate();
        _ctx.Supervisor.Raise(new SupervisorStatus(state, new LaunchRequest("ASSETTO_64BIT", "PitChief-Spike"), null, []));
        Assert.Equal(expected, Session.CrewChief.State);
    }

    [Fact]
    public void A_crewchief_process_started_by_hand_blocks_applying()
    {
        _ctx.Activate();
        Assert.False(Session.CrewChief.IsProcessRunning);

        _ctx.ProcessHost.Running = new FakeRunningProcess();

        Assert.True(Session.CrewChief.IsProcessRunning);
        Assert.True(Session.Coordinator.ApplyBlocked);
    }

    [Fact]
    public void Bar_is_hidden_without_pending_changes()
        => Assert.Empty(_ctx.RenderWithServices<PendingChangesBar>().FindAll("#pending-changes"));

    [Fact]
    public void Main_layout_contains_the_bar()
        => Assert.Contains("pending-changes-host", _ctx.RenderWithServices<MainLayout>().Markup);
}
