using System.Text.Json.Nodes;
using PitChief.Bridge.Spotter;
using PitChief.Core;
using PitChief.Settings;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

/// <summary>CrewChief launched only as the spotter: shared memory on, MQTT off, the launched game allowed.</summary>
public sealed class SpotterLaunchStepTests : IDisposable
{
    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Profiles", "defaultSettings.json");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly string _profiles;
    private readonly ProfileStore _store;

    public SpotterLaunchStepTests()
    {
        _profiles = Path.Combine(_root, "Profiles");
        Directory.CreateDirectory(_profiles);
        File.Copy(FixturePath, Path.Combine(_profiles, "Liga.json"));
        _store = new ProfileStore(_profiles, Path.Combine(_root, "backups"), new FakeClock());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private JsonObject UserSettings()
        => JsonNode.Parse(File.ReadAllText(Path.Combine(_profiles, "Liga.json")))!["userSettings"]!.AsObject();

    private Task RunAsync(string game) => new SpotterLaunchStep(_store).RunAsync(new LaunchRequest(game, "Liga"), CancellationToken.None);

    [Fact]
    public async Task Spotter_step_enables_shared_memory_and_disables_mqtt()
    {
        await RunAsync("ASSETTO_64BIT");

        Assert.True(UserSettings()["enable_shared_memory"]!.GetValue<bool>());
        Assert.False(UserSettings()["enable_mqtt_telemetry"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Radio_test_button_is_bound_before_crewchief_starts()
    {
        var controllers = new PitChief.Settings.Controllers.ControllerDataStore(Path.Combine(_profiles, "ControllerData"), Path.Combine(_root, "backups"), new FakeClock());
        Directory.CreateDirectory(Path.Combine(_profiles, "ControllerData"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Profiles", "ControllerData", "PitChief-Spike.json"), Path.Combine(_profiles, "ControllerData", "Liga.json"));

        await new SpotterLaunchStep(_store, controllers).RunAsync(new LaunchRequest("ASSETTO_64BIT", "Liga"), CancellationToken.None);

        Assert.Equal(PitChief.Settings.Controllers.RadioTestBinding.DefaultKey, PitChief.Settings.Controllers.RadioTestBinding.KeyboardKey(controllers.Read("Liga")));
    }

    [Fact]
    public async Task Launched_game_is_added_to_a_game_limit_that_lacks_it()
    {
        // Step 0: an AC-only profile made CrewChief refuse "-game LMU" and stay silent.
        _store.ApplyOverrides("Liga", new Dictionary<string, JsonNode?> { ["limit_available_games"] = "ASSETTO_64BIT" });

        await RunAsync("LMU");

        Assert.Equal("ASSETTO_64BIT,LMU", UserSettings()["limit_available_games"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("LMU, ASSETTO_64BIT")]
    public async Task Game_limit_is_left_alone_when_empty_or_already_allowing_the_game(string limit)
    {
        _store.ApplyOverrides("Liga", new Dictionary<string, JsonNode?> { ["limit_available_games"] = limit });

        await RunAsync("LMU");

        Assert.Equal(limit, UserSettings()["limit_available_games"]!.GetValue<string>());
    }
}
