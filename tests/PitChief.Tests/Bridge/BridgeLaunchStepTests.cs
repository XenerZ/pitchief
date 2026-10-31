using System.Text.Json.Nodes;
using PitChief.Bridge.Config;
using PitChief.Core;
using PitChief.Settings;
using PitChief.Supervisor;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

public sealed class BridgeLaunchStepTests : IDisposable
{
    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Profiles", "defaultSettings.json");

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    private readonly CrewChiefPaths _paths;
    private readonly string _profiles;
    private readonly string _backups;
    private readonly ProfileStore _store;

    public BridgeLaunchStepTests()
    {
        _paths = new CrewChiefPaths(Path.Combine(_root, "install"), Path.Combine(_root, "Documents", "CrewChiefV4"));
        _profiles = _paths.ProfilesFolder;
        _backups = Path.Combine(_root, "backups");
        Directory.CreateDirectory(_profiles);
        File.Copy(FixturePath, Path.Combine(_profiles, "Wyścig liga.json"));
        File.Copy(FixturePath, Path.Combine(_profiles, "defaultSettings.json"));
        _store = new ProfileStore(_profiles, _backups, new FakeClock());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private JsonObject UserSettings(string profile)
        => JsonNode.Parse(File.ReadAllText(Path.Combine(_profiles, profile + ".json")))!["userSettings"]!.AsObject();

    private BridgeLaunchStep NewStep(Func<int>? port = null, Func<string>? driver = null)
        => new(new MqttConfigWriter(_paths, _backups), _store, port ?? (() => 1883), driver ?? (() => "pitchief"));

    [Fact]
    public async Task Launch_step_applies_bridge_keys_to_profile()
    {
        var untouchedBefore = File.ReadAllText(Path.Combine(_profiles, "defaultSettings.json"));
        var keysBefore = UserSettings("Wyścig liga").Count;

        await NewStep(driver: () => "pitchief").RunAsync(new LaunchRequest("ACC", "Wyścig liga"), CancellationToken.None);

        var settings = UserSettings("Wyścig liga");
        Assert.True(settings["enable_mqtt_telemetry"]!.GetValue<bool>());
        Assert.True(settings["enable_shared_memory"]!.GetValue<bool>());
        Assert.Equal("pitchief", settings["mqtt_topic_drivername"]!.GetValue<string>());
        // M0/E2: 40 ms gives 21-22 Hz; 50 ms is capped at 16 Hz by the Windows timer.
        Assert.Equal(40, settings["update_interval"]!.GetValue<int>());
        Assert.Equal(keysBefore, settings.Count);
        Assert.Equal(untouchedBefore, File.ReadAllText(Path.Combine(_profiles, "defaultSettings.json")));
    }

    [Fact]
    public async Task Launch_step_writes_mqtt_config_for_the_current_broker_port()
    {
        var port = 1883;
        var step = NewStep(port: () => port);

        await step.RunAsync(new LaunchRequest("ACC", "Wyścig liga"), CancellationToken.None);
        Assert.Equal(1883, JsonNode.Parse(File.ReadAllText(_paths.MqttConfigPath))!["Port"]!.GetValue<int>());

        // The broker may come back on another port after a restart; the step reads it on every run.
        port = 51234;
        await step.RunAsync(new LaunchRequest("ACC", "Wyścig liga"), CancellationToken.None);
        Assert.Equal(51234, JsonNode.Parse(File.ReadAllText(_paths.MqttConfigPath))!["Port"]!.GetValue<int>());
    }

    [Fact]
    public void Launch_step_order_is_after_profile_step()
    {
        var bridge = NewStep();
        var profile = new ProfileLaunchStep(_store);

        Assert.Equal(10, bridge.Order);
        Assert.True(bridge.Order > profile.Order);
    }
}
