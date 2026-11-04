using PitChief.Core;

namespace PitChief.Tests.Core;

public sealed class AppSettingsStoreTests : IDisposable
{
    private readonly string _folder =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    private string TempPath() => Path.Combine(_folder, "pitchief.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Load_returns_defaults_when_file_missing()
        => Assert.Equal("pl", new AppSettingsStore(TempPath()).Load().Language);

    [Fact]
    public void Load_returns_defaults_when_file_is_corrupt()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(TempPath(), "{ nie json");
        var store = new AppSettingsStore(TempPath());

        Assert.Equal("http://127.0.0.1:8888", store.Load().SimHubAddress);
    }

    [Fact]
    public void Old_settings_file_with_broker_port_still_loads()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(TempPath(), "{\"Language\":\"en\",\"BrokerPort\":1884,\"DriverTopicName\":\"x\"}");

        var loaded = new AppSettingsStore(TempPath()).Load();

        Assert.Equal("en", loaded.Language);
        Assert.Equal("http://127.0.0.1:8888", loaded.SimHubAddress);
    }

    [Fact]
    public void Save_then_Load_roundtrips()
    {
        var store = new AppSettingsStore(TempPath());
        var saved = new AppSettings
        {
            CrewChiefFolder = @"E:\GRY\CrewChief",
            LastProfile = "Wyścig liga",
            LastGameId = "LMU",
            ReplaceShortcuts = true,
            SimHubAddress = "http://192.168.1.5:8888",
            AssettoCorsaFolder = @"F:\Steam\steamapps\common\assettocorsa",
            LastLaunchedPid = 4242,
            LastLaunchedAt = new DateTimeOffset(2026, 10, 30, 12, 0, 0, TimeSpan.Zero),
            DefaultProfiles = new Dictionary<string, string> { ["ASSETTO_64BIT"] = "Wyścig liga", ["LMU"] = "LMU" },
        };

        store.Save(saved);

        Assert.Equal(saved, store.Load());
        Assert.NotEqual(saved, saved with { DefaultProfiles = new Dictionary<string, string> { ["LMU"] = "LMU" } });
        Assert.NotEqual(saved, saved with { SimHubAddress = "http://127.0.0.1:8888" });
        Assert.NotEqual(saved, saved with { AssettoCorsaFolder = null });
    }
}
