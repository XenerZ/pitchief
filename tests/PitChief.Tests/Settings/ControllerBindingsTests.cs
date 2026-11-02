using System.Text.Json.Nodes;
using PitChief.Core.Input;
using PitChief.Settings;
using PitChief.Settings.Controllers;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Settings;

public sealed class ControllerBindingsTests : IDisposable
{
    private const string Keyboard = "6f1d2b61-d5a0-11cf-bfc7-444553540000";
    private static readonly string[] FixtureProfiles = ["Assetto", "LMU", "PitChief-Spike", "defaultSettings"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();

    public ControllerBindingsTests()
    {
        Directory.CreateDirectory(Folder);
        foreach (var p in FixtureProfiles)
            File.Copy(SchemaFixtures.Path($"Profiles/ControllerData/{p}.json"), Path.Combine(Folder, p + ".json"));
        Store = new ControllerDataStore(Folder, Backups, _clock);
    }

    private string Folder => Path.Combine(_root, "ControllerData");

    private string Backups => Path.Combine(_root, "backups");

    private ControllerDataStore Store { get; }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static JsonNode Original(string profile)
        => JsonNode.Parse(File.ReadAllText(SchemaFixtures.Path($"Profiles/ControllerData/{profile}.json")))!;

    private static ButtonAssignment Of(ControllerDataFile file, string action) => file.Assignments.Single(a => a.Action == action);

    private static readonly ButtonPress BoxButton5 = new("aaaaaaaa-0000-0000-0000-000000000001", "Button box", 24, 5, false, 0);

    [Fact]
    public void Round_trip_without_changes_is_semantically_identical()
    {
        foreach (var p in FixtureProfiles)
            Assert.True(JsonNode.DeepEquals(Original(p), Store.Read(p).ToJson()), p);
    }

    [Fact]
    public void Keyboard_assignment_matches_crewchief_format()
    {
        var a = Of(Store.Read("PitChief-Spike"), "talk_to_crew_chief");
        Assert.Equal((Keyboard, 47, true), (a.DeviceGuid, a.ButtonIndex, a.IsAssigned));
        Assert.False(Of(Store.Read("Assetto"), "talk_to_crew_chief").IsAssigned);
    }

    [Fact]
    public void Assign_sets_button_and_adds_unknown_device()
    {
        var file = Store.Read("Assetto");

        var result = ControllerBindings.Assign(file, "talk_to_crew_chief", BoxButton5, moveFromConflict: false);

        var a = Of(result, "talk_to_crew_chief");
        Assert.Equal((BoxButton5.DeviceGuid, 5, false, 0), (a.DeviceGuid, a.ButtonIndex, a.UsePov, a.PovValue));
        Assert.Contains(result.Devices, d => d.Guid == BoxButton5.DeviceGuid && d.Name == "Button box" && d.DeviceType == 24);
        Assert.Equal(file.Assignments.Count, result.Assignments.Count);
        Assert.Equal(file.Devices.Count + 1, result.Devices.Count);
        Assert.False(Of(file, "talk_to_crew_chief").IsAssigned); // the original is not changed
    }

    [Fact]
    public void Assigning_a_known_device_does_not_duplicate_it()
    {
        var file = Store.Read("Assetto");
        var wheel = file.Devices[0];
        var result = ControllerBindings.Assign(file, "toggle_mute", new ButtonPress(wheel.Guid, wheel.Name, wheel.DeviceType, 2, false, 0), false);
        Assert.Equal(file.Devices.Count, result.Devices.Count);
    }

    [Fact]
    public void Conflict_is_reported_and_move_clears_the_other_action()
    {
        var file = ControllerBindings.Assign(Store.Read("Assetto"), "toggle_mute", BoxButton5, false);

        Assert.Equal("toggle_mute", ControllerBindings.ConflictFor(file, BoxButton5, "talk_to_crew_chief"));
        Assert.Null(ControllerBindings.ConflictFor(file, BoxButton5, "toggle_mute"));
        Assert.Null(ControllerBindings.ConflictFor(file, BoxButton5 with { ButtonIndex = 6 }, "talk_to_crew_chief"));

        var moved = ControllerBindings.Assign(file, "talk_to_crew_chief", BoxButton5, moveFromConflict: true);
        Assert.False(Of(moved, "toggle_mute").IsAssigned);
        Assert.True(Of(moved, "talk_to_crew_chief").IsAssigned);
    }

    [Fact]
    public void Clear_resets_to_unassigned_values()
    {
        var file = ControllerBindings.Clear(Store.Read("PitChief-Spike"), "talk_to_crew_chief");
        var a = Of(file, "talk_to_crew_chief");
        Assert.Equal(("", -1, false, 0), (a.DeviceGuid, a.ButtonIndex, a.UsePov, a.PovValue));
    }

    [Fact]
    public void Pov_press_is_stored_with_pov_value_and_conflicts_only_on_the_same_direction()
    {
        var up = new ButtonPress(BoxButton5.DeviceGuid, "Button box", 24, 0, true, 0);
        var file = ControllerBindings.Assign(Store.Read("Assetto"), "volume_up", up, false);

        var a = Of(file, "volume_up");
        Assert.Equal((true, 0, 0), (a.UsePov, a.PovValue, a.ButtonIndex));
        Assert.Null(ControllerBindings.ConflictFor(file, up with { PovValue = 18000 }, "volume_down"));
        Assert.Equal("volume_up", ControllerBindings.ConflictFor(file, up, "volume_down"));
        Assert.Null(ControllerBindings.ConflictFor(file, up with { UsePov = false }, "volume_down"));
    }

    [Fact]
    public void Unknown_action_is_appended()
    {
        var file = ControllerBindings.Assign(Store.Read("Assetto"), "brand_new_action", BoxButton5, false);
        Assert.True(Of(file, "brand_new_action").IsAssigned);
    }

    [Fact]
    public void Write_backs_up_and_keeps_ten()
    {
        var file = ControllerBindings.Assign(Store.Read("Assetto"), "toggle_mute", BoxButton5, false);
        for (var i = 0; i < 12; i++)
        {
            Store.Write("Assetto", file);
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(10, Directory.GetFiles(Path.Combine(Backups, "controllerdata", "Assetto"), "*.json").Length);
        Assert.True(Of(Store.Read("Assetto"), "toggle_mute").IsAssigned);
    }

    [Fact]
    public void Restore_brings_back_the_previous_file()
    {
        var backup = Store.Write("Assetto", ControllerBindings.Assign(Store.Read("Assetto"), "toggle_mute", BoxButton5, false))!;
        _clock.Advance(TimeSpan.FromSeconds(1));

        Store.RestoreBackup("Assetto", backup);

        Assert.True(JsonNode.DeepEquals(Original("Assetto"), Store.Read("Assetto").ToJson()));
    }

    [Fact]
    public void Missing_file_reads_as_empty_and_corrupt_file_throws()
    {
        var empty = Store.Read("Nowy");
        Assert.Empty(empty.Assignments);
        Assert.Empty(empty.Devices);

        File.WriteAllText(Path.Combine(Folder, "Zepsuty.json"), "{ not json");
        Assert.Throws<ProfileCorruptException>(() => Store.Read("Zepsuty"));
    }
}
