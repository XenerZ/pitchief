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

        Assert.Equal(1883, store.Load().BrokerPort);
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
            BrokerPort = 1884,
            LastLaunchedPid = 4242,
            LastLaunchedAt = new DateTimeOffset(2026, 10, 30, 12, 0, 0, TimeSpan.Zero),
            DefaultProfiles = new Dictionary<string, string> { ["ASSETTO_64BIT"] = "Wyścig liga", ["LMU"] = "LMU" },
        };

        store.Save(saved);

        Assert.Equal(saved, store.Load());
        Assert.NotEqual(saved, saved with { DefaultProfiles = new Dictionary<string, string> { ["LMU"] = "LMU" } });
    }
}
