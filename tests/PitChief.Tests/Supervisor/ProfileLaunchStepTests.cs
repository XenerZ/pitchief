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

    [Fact]
    public async Task Applies_launch_keys_to_requested_profile()
    {
        var store = new ProfileStore(_profiles, Path.Combine(_root, "backups"), new FakeClock());
        var step = new ProfileLaunchStep(store);
        var untouchedBefore = File.ReadAllText(Path.Combine(_profiles, "defaultSettings.json"));
        var keysBefore = UserSettings("Wyścig liga").Count;

        await step.RunAsync(new LaunchRequest("ACC", "Wyścig liga"), CancellationToken.None);

        Assert.Equal(0, step.Order);
        var settings = UserSettings("Wyścig liga");
        Assert.True(settings["run_immediately"]!.GetValue<bool>());
        Assert.True(settings["minimize_on_startup"]!.GetValue<bool>());
        Assert.True(settings["minimize_to_tray"]!.GetValue<bool>());
        Assert.Equal(keysBefore, settings.Count);
        Assert.Equal(untouchedBefore, File.ReadAllText(Path.Combine(_profiles, "defaultSettings.json")));
    }
}
