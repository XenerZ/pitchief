using System.Text.Json.Nodes;
using PitChief.Core;
using PitChief.Settings;
using PitChief.Supervisor;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Supervisor;

public sealed class ProfileLaunchStepTests : IDisposable
{
    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Profiles", "defaultSettings.json");

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    private readonly string _profiles;

    public ProfileLaunchStepTests()
    {
        _profiles = Path.Combine(_root, "Profiles");
        Directory.CreateDirectory(_profiles);
        File.Copy(FixturePath, Path.Combine(_profiles, "defaultSettings.json"));
        File.Copy(FixturePath, Path.Combine(_profiles, "Wyścig liga.json"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private JsonObject UserSettings(string profile)
        => JsonNode.Parse(File.ReadAllText(Path.Combine(_profiles, profile + ".json")))!["userSettings"]!.AsObject();

    private void SetUserSettings(string profile, params (string Key, bool Value)[] values)
    {
        var path = Path.Combine(_profiles, profile + ".json");
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var (key, value) in values) root["userSettings"]![key] = value;
        File.WriteAllText(path, root.ToJsonString());
    }

    [Fact]
    public async Task Applies_launch_keys_to_requested_profile()
    {
        var store = new ProfileStore(_profiles, Path.Combine(_root, "backups"), new FakeClock());
        var step = new ProfileLaunchStep(store);
        // As left by CrewChief's own UI, or by an older PitChief that turned minimizing on.
        SetUserSettings("Wyścig liga", ("run_immediately", false), ("minimize_on_startup", true), ("minimize_to_tray", true));
        var untouchedBefore = File.ReadAllText(Path.Combine(_profiles, "defaultSettings.json"));
        var keysBefore = UserSettings("Wyścig liga").Count;

        await step.RunAsync(new LaunchRequest("ACC", "Wyścig liga"), CancellationToken.None);

        Assert.Equal(0, step.Order);
        var settings = UserSettings("Wyścig liga");
        Assert.True(settings["run_immediately"]!.GetValue<bool>());
        // M0/E4: CrewChief's minimize settings do not hide its window (the supervisor does); M0/E9: minimizing at
        // start-up is a likely trigger of the "Fatal error during start up" race, so both are turned off.
        Assert.False(settings["minimize_on_startup"]!.GetValue<bool>());
        Assert.False(settings["minimize_to_tray"]!.GetValue<bool>());
        Assert.Equal(keysBefore, settings.Count);
        Assert.Equal(untouchedBefore, File.ReadAllText(Path.Combine(_profiles, "defaultSettings.json")));
    }

    [Fact]
    public async Task Missing_profile_fails_with_a_clear_message()
    {
        var step = new ProfileLaunchStep(new ProfileStore(_profiles, Path.Combine(_root, "backups"), new FakeClock()));

        var error = await Assert.ThrowsAsync<ProfileNotFoundException>(
            () => step.RunAsync(new LaunchRequest("ACC", "Nie ma"), CancellationToken.None));

        Assert.Equal("Profile 'Nie ma' does not exist.", error.Message);
    }
}
