using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Core;
using PitChief.Core.Input;
using PitChief.Settings;
using PitChief.Settings.Apply;
using PitChief.Settings.Controllers;
using PitChief.Settings.Draft;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Settings;

public sealed class ApplyCoordinatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly FakeCrewChiefControl _crewChief = new();
    private readonly FakeDrivingStatus _driving = new();

    public ApplyCoordinatorTests()
    {
        Directory.CreateDirectory(ControllerFolder);
        File.WriteAllText(ProfilePath("Liga"), """{ "userSettings": { "spotter_clear_delay": 300, "enable_spotter": true } }""");
        File.WriteAllText(ProfilePath("Inny"), """{ "userSettings": {} }""");
        File.Copy(SchemaFixtures.Path("Profiles/ControllerData/Assetto.json"), Path.Combine(ControllerFolder, "Liga.json"));
        Profiles = new ProfileStore(ProfilesFolder, Backups, _clock);
        Controllers = new ControllerDataStore(ControllerFolder, Backups, _clock);
        Coordinator = new ApplyCoordinator(Profiles, Controllers, _crewChief, _driving, _clock, NullLogger<ApplyCoordinator>.Instance);
        _crewChief.OnStop = () => _crewChief.Log.Add("stop:" + Saved("spotter_clear_delay"));
        _crewChief.OnStart = () => _crewChief.Log.Add("start:" + Saved("spotter_clear_delay"));
    }

    private string ProfilesFolder => Path.Combine(_root, "Profiles");

    private string ControllerFolder => Path.Combine(ProfilesFolder, "ControllerData");

    private string Backups => Path.Combine(_root, "backups");

    private ProfileStore Profiles { get; }

    private ControllerDataStore Controllers { get; }

    private ApplyCoordinator Coordinator { get; }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string ProfilePath(string name) => Path.Combine(ProfilesFolder, name + ".json");

    private string? Saved(string key) => Profiles.Read("Liga")["userSettings"]![key]?.ToJsonString();

    private SettingsDraft Open(string profile = "Liga")
    {
        var draft = new SettingsDraft(SchemaFixtures.Minimal(), profile, Profiles.Read(profile)["userSettings"]!.AsObject());
        Coordinator.Open(draft);
        return draft;
    }

    private SettingsDraft OpenWithChange()
    {
        var draft = Open();
        // Unknown to the minimal schema: edited by its JSON type, like any profile key.
        draft.Set("spotter_clear_delay", JsonValue.Create(400));
        return draft;
    }

    private void RunningLiga() => _crewChief.Running = new LaunchRequest("ASSETTO_64BIT", "Liga");

    private void OnTrack()
    {
        _driving.InSession = true;
        _driving.InPit = false;
        _driving.LastTelemetryAt = _clock.UtcNow;
    }

    [Fact]
    public async Task Not_running_profile_is_saved_immediately_without_restart()
    {
        _crewChief.Running = new LaunchRequest("ASSETTO_64BIT", "Inny");
        OnTrack();
        var draft = OpenWithChange();

        await Coordinator.RequestApplyAsync();

        Assert.Equal("400", Saved("spotter_clear_delay"));
        Assert.Empty(_crewChief.Log);
        Assert.Equal(ApplyState.Clean, Coordinator.State);
        Assert.Equal(0, draft.Count);
    }

    [Fact]
    public async Task Off_track_applies_with_stop_write_start_in_that_order()
    {
        RunningLiga();
        OpenWithChange();

        await Coordinator.RequestApplyAsync();

        Assert.Equal(["stop:300", "start:400"], _crewChief.Log);
        Assert.Equal(new LaunchRequest("ASSETTO_64BIT", "Liga"), _crewChief.Started.Single());
        Assert.Equal(ApplyState.Clean, Coordinator.State);
        Assert.True(Coordinator.CanUndo);
    }

    [Fact]
    public async Task On_track_asks_when()
    {
        RunningLiga();
        OnTrack();
        OpenWithChange();

        await Coordinator.RequestApplyAsync();

        Assert.Equal(ApplyState.AskWhen, Coordinator.State);
        Assert.Equal("300", Saved("spotter_clear_delay"));
        Assert.Empty(_crewChief.Log);

        await Coordinator.ApplyNowAsync();
        Assert.Equal("400", Saved("spotter_clear_delay"));
    }

    [Fact]
    public async Task In_pit_choice_waits_until_pit_lane()
    {
        RunningLiga();
        OnTrack();
        OpenWithChange();
        await Coordinator.RequestApplyAsync();

        Coordinator.ApplyInPit();
        await Coordinator.TickAsync();
        Assert.Equal(ApplyState.Pending, Coordinator.State);
        Assert.Equal("300", Saved("spotter_clear_delay"));

        _driving.InPit = true;
        await Coordinator.TickAsync();

        Assert.Equal("400", Saved("spotter_clear_delay"));
        Assert.Equal(ApplyState.Clean, Coordinator.State);
    }

    [Fact]
    public async Task Pending_applies_after_ten_seconds_without_telemetry()
    {
        RunningLiga();
        OnTrack();
        OpenWithChange();
        await Coordinator.RequestApplyAsync();
        Coordinator.ApplyInPit();

        _clock.Advance(TimeSpan.FromSeconds(9));
        await Coordinator.TickAsync();
        Assert.Equal(ApplyState.Pending, Coordinator.State);

        _clock.Advance(TimeSpan.FromSeconds(2));
        await Coordinator.TickAsync();
        Assert.Equal("400", Saved("spotter_clear_delay"));
    }

    [Fact]
    public async Task Cancel_pending_keeps_the_draft()
    {
        RunningLiga();
        OnTrack();
        var draft = OpenWithChange();
        await Coordinator.RequestApplyAsync();
        Coordinator.ApplyInPit();

        Coordinator.CancelPending();

        Assert.Equal(ApplyState.Draft, Coordinator.State);
        Assert.Equal(1, draft.Count);
    }

    [Fact]
    public async Task Busy_crewchief_blocks_apply_and_pending_waits()
    {
        RunningLiga();
        _crewChief.State = CrewChiefRunState.Busy;
        OpenWithChange();

        Assert.True(Coordinator.ApplyBlocked);
        await Coordinator.ApplyNowAsync();
        Assert.Equal(ApplyState.Pending, Coordinator.State);

        _driving.InPit = true;
        await Coordinator.TickAsync();
        Assert.Equal("300", Saved("spotter_clear_delay"));

        _crewChief.State = CrewChiefRunState.Running;
        await Coordinator.TickAsync();
        Assert.Equal("400", Saved("spotter_clear_delay"));
    }

    [Fact]
    public async Task External_changes_to_the_profile_survive()
    {
        OpenWithChange();
        Profiles.WriteOverrides("Liga", new Dictionary<string, JsonNode?> { ["acs_install_path"] = JsonValue.Create(@"F:\Steam\AC") });

        await Coordinator.RequestApplyAsync();

        Assert.Equal("400", Saved("spotter_clear_delay"));
        Assert.Equal("\"F:\\\\Steam\\\\AC\"", Saved("acs_install_path"));
    }

    [Fact]
    public async Task Write_failure_keeps_the_draft_and_restarts_crewchief()
    {
        RunningLiga();
        var draft = OpenWithChange();
        File.SetAttributes(ProfilePath("Liga"), FileAttributes.ReadOnly);

        await Coordinator.RequestApplyAsync();

        Assert.Equal(ApplyState.Error, Coordinator.State);
        Assert.False(string.IsNullOrEmpty(Coordinator.LastError));
        Assert.Equal(1, draft.Count);
        Assert.Equal(["stop:300", "start:300"], _crewChief.Log);
    }

    [Fact]
    public async Task Undo_restores_the_files_from_before_the_last_apply()
    {
        RunningLiga();
        var draft = OpenWithChange();
        draft.SetBinding("toggle_mute", new ButtonPress("aaaaaaaa-0000-0000-0000-000000000001", "Box", 24, 5, false, 0));
        await Coordinator.RequestApplyAsync();
        _clock.Advance(TimeSpan.FromSeconds(1));

        await Coordinator.UndoLastAsync();

        Assert.Equal("300", Saved("spotter_clear_delay"));
        Assert.False(Controllers.Read("Liga").Assignments.Single(a => a.Action == "toggle_mute").IsAssigned);
        Assert.False(Coordinator.CanUndo);
        Assert.Equal(["stop:300", "start:400", "stop:400", "start:300"], _crewChief.Log);
    }

    [Fact]
    public async Task Binding_changes_are_written_to_controller_data()
    {
        var draft = Open();
        draft.SetBinding("toggle_mute", new ButtonPress("aaaaaaaa-0000-0000-0000-000000000001", "Box", 24, 5, false, 0));

        await Coordinator.RequestApplyAsync();

        var mute = Controllers.Read("Liga").Assignments.Single(a => a.Action == "toggle_mute");
        Assert.Equal(("aaaaaaaa-0000-0000-0000-000000000001", 5), (mute.DeviceGuid, mute.ButtonIndex));
        Assert.Equal(0, draft.Count);
    }

    [Fact]
    public async Task Editing_while_pending_adds_to_the_draft()
    {
        RunningLiga();
        OnTrack();
        var draft = OpenWithChange();
        await Coordinator.RequestApplyAsync();
        Coordinator.ApplyInPit();

        draft.Set("enable_spotter", JsonValue.Create(false));
        _driving.InPit = true;
        await Coordinator.TickAsync();

        Assert.Equal("false", Saved("enable_spotter"));
        Assert.Equal("400", Saved("spotter_clear_delay"));
    }

    [Fact]
    public async Task Undo_queued_behind_an_apply_does_not_write_once_crewchief_turned_busy()
    {
        RunningLiga();
        var draft = OpenWithChange();
        await Coordinator.RequestApplyAsync();                 // 300 -> 400, undo available
        draft.Set("spotter_clear_delay", JsonValue.Create(500));
        var startGate = new TaskCompletionSource();
        _crewChief.StartGate = startGate.Task;
        var second = Coordinator.RequestApplyAsync();          // 400 -> 500, holds the gate in StartAsync

        var undo = Coordinator.UndoLastAsync();                // CrewChief runs: passes the outer check, waits
        _crewChief.State = CrewChiefRunState.Busy;             // the watchdog takes over
        _crewChief.Running = null;
        startGate.SetResult();
        await Task.WhenAll(second, undo);

        Assert.Equal("500", Saved("spotter_clear_delay"));
        Assert.Equal(["stop:300", "start:400", "stop:400", "start:500"], _crewChief.Log);
    }

    [Fact]
    public async Task CrewChief_still_running_after_stop_aborts_the_write()
    {
        RunningLiga();
        _crewChief.ProcessSurvivesStop = true;
        var draft = OpenWithChange();

        await Coordinator.RequestApplyAsync();

        Assert.Equal(ApplyState.Error, Coordinator.State);
        Assert.Equal("300", Saved("spotter_clear_delay"));
        Assert.Equal(1, draft.Count);
        Assert.DoesNotContain(_crewChief.Log, l => l.StartsWith("start", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Foreign_crewchief_process_blocks_a_direct_write()
    {
        _crewChief.State = CrewChiefRunState.Stopped;
        _crewChief.ProcessRunning = true; // started by hand, PitChief does not supervise it
        OpenWithChange();

        await Coordinator.RequestApplyAsync();

        Assert.Equal("300", Saved("spotter_clear_delay"));
        Assert.True(Coordinator.ApplyBlocked);
    }

    [Fact]
    public async Task Edits_while_applying_are_refused_and_nothing_is_lost()
    {
        RunningLiga();
        var stopGate = new TaskCompletionSource();
        _crewChief.StopGate = stopGate.Task;
        var draft = OpenWithChange();
        var apply = Coordinator.RequestApplyAsync();

        var result = draft.Set("enable_spotter", JsonValue.Create(false));
        stopGate.SetResult();
        await apply;

        Assert.Equal((ValidationKind.Error, "SettingsLocked"), (result.Kind, result.MessageKey));
        Assert.Equal(0, draft.Count);
        Assert.Equal("true", Saved("enable_spotter"));
        Assert.Equal(ValidationKind.Ok, draft.Set("enable_spotter", JsonValue.Create(false)).Kind);
    }

    [Fact]
    public async Task Controller_data_failure_puts_the_profile_back()
    {
        RunningLiga();
        var draft = OpenWithChange();
        draft.SetBinding("toggle_mute", new ButtonPress("aaaaaaaa-0000-0000-0000-000000000001", "Box", 24, 5, false, 0));
        File.SetAttributes(Path.Combine(ControllerFolder, "Liga.json"), FileAttributes.ReadOnly);

        await Coordinator.RequestApplyAsync();

        Assert.Equal(ApplyState.Error, Coordinator.State);
        Assert.Equal("300", Saved("spotter_clear_delay"));
        Assert.Equal(2, draft.Count);
        Assert.Equal(["stop:300", "start:300"], _crewChief.Log);
    }

    [Fact]
    public async Task Queued_ticks_after_a_failure_do_not_restart_crewchief_again()
    {
        RunningLiga();
        OnTrack();
        OpenWithChange();
        await Coordinator.RequestApplyAsync();
        Coordinator.ApplyInPit();
        File.SetAttributes(ProfilePath("Liga"), FileAttributes.ReadOnly);
        _driving.InPit = true;

        await Task.WhenAll(Coordinator.TickAsync(), Coordinator.TickAsync(), Coordinator.TickAsync());

        Assert.Equal(ApplyState.Error, Coordinator.State);
        Assert.Equal(["stop:300", "start:300"], _crewChief.Log);
    }

    [Fact]
    public async Task Emptying_the_draft_while_pending_cancels_the_restart()
    {
        RunningLiga();
        OnTrack();
        var draft = OpenWithChange();
        await Coordinator.RequestApplyAsync();
        Coordinator.ApplyInPit();

        draft.Discard();
        _driving.InPit = true;
        await Coordinator.TickAsync();

        Assert.Equal(ApplyState.Clean, Coordinator.State);
        Assert.Empty(_crewChief.Log);
    }

    [Fact]
    public void Empty_draft_is_clean()
    {
        Open();
        Assert.Equal(ApplyState.Clean, Coordinator.State);
    }

    private sealed class FakeCrewChiefControl : ICrewChiefControl
    {
        public CrewChiefRunState State { get; set; } = CrewChiefRunState.Running;

        public LaunchRequest? Running { get; set; }

        public List<string> Log { get; } = [];

        public List<LaunchRequest> Started { get; } = [];

        public Action? OnStop { get; set; }

        public Action? OnStart { get; set; }

        public Task? StopGate { get; set; }

        public Task? StartGate { get; set; }

        /// <summary>A CrewChief process exists (e.g. started by hand).</summary>
        public bool ProcessRunning { get; set; }

        /// <summary>StopAsync returns but the process keeps running.</summary>
        public bool ProcessSurvivesStop { get; set; }

        public bool IsProcessRunning => ProcessRunning || Running is not null;

        public string? ProfileInUse => Running?.ProfileName;

        public event Action? Changed;

        public async Task StopAsync(CancellationToken ct)
        {
            OnStop?.Invoke();
            if (StopGate is { } gate) await gate;
            if (!ProcessSurvivesStop) Running = null;
            else ProcessRunning = true;
            Changed?.Invoke();
        }

        public async Task StartAsync(LaunchRequest request, CancellationToken ct)
        {
            Started.Add(request);
            OnStart?.Invoke();
            if (StartGate is { } gate) await gate;
            if (State != CrewChiefRunState.Busy) Running = request;
        }
    }

    private sealed class FakeDrivingStatus : IDrivingStatus
    {
        public bool InSession { get; set; }

        public bool InPit { get; set; }

        public DateTimeOffset? LastTelemetryAt { get; set; }

        public event Action? Changed;

        public void Raise() => Changed?.Invoke();
    }
}
