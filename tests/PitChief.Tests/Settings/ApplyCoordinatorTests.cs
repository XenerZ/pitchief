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

        public event Action? Changed;

        public Task StopAsync(CancellationToken ct)
        {
            OnStop?.Invoke();
            Changed?.Invoke();
            return Task.CompletedTask;
        }

        public Task StartAsync(LaunchRequest request, CancellationToken ct)
        {
            Started.Add(request);
            OnStart?.Invoke();
            return Task.CompletedTask;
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
