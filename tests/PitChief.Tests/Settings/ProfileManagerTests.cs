using System.Text.Json.Nodes;
using PitChief.Core;
using PitChief.Settings;
using PitChief.Settings.Controllers;
using PitChief.Settings.Profiles;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Settings;

public sealed class ProfileManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();

    public ProfileManagerTests()
    {
        Directory.CreateDirectory(ProfilesFolder);
        Directory.CreateDirectory(ControllerFolder);
        File.Copy(SchemaFixtures.Path("Profiles/defaultSettings.json"), Path.Combine(ProfilesFolder, "defaultSettings.json"));
        Profiles = new ProfileStore(ProfilesFolder, Backups, _clock);
        Controllers = new ControllerDataStore(ControllerFolder, Backups, _clock);
        Settings = new AppSettingsStore(Path.Combine(_root, "pitchief.json"));
        Manager = new ProfileManager(Profiles, Controllers, Settings, () => Running);
    }

    private string ProfilesFolder => Path.Combine(_root, "Profiles");

    private string ControllerFolder => Path.Combine(ProfilesFolder, "ControllerData");

    private string Backups => Path.Combine(_root, "backups");

    private ProfileStore Profiles { get; }

    private ControllerDataStore Controllers { get; }

    private AppSettingsStore Settings { get; }

    private ProfileManager Manager { get; }

    private string? Running { get; set; }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void Seed(string name, string json = """{ "userSettings": { "x": 1 } }""")
        => File.WriteAllText(Path.Combine(ProfilesFolder, name + ".json"), json);

    private void SeedControllerData(string name)
        => File.Copy(SchemaFixtures.Path("Profiles/ControllerData/Assetto.json"), Path.Combine(ControllerFolder, name + ".json"));

    private static Dictionary<string, string> Defaults(string game, string profile) => new() { [game] = profile };

    [Fact]
    public void Rename_moves_profile_and_controller_data_and_updates_app_settings()
    {
        Seed("Liga");
        SeedControllerData("Liga");
        Settings.Save(new AppSettings { LastProfile = "Liga", DefaultProfiles = Defaults("ACC", "Liga") });

        Manager.Rename("Liga", "Liga 2026");

        Assert.True(Profiles.Exists("Liga 2026"));
        Assert.False(Profiles.Exists("Liga"));
        Assert.True(Controllers.Exists("Liga 2026"));
        Assert.False(Controllers.Exists("Liga"));
        var s = Settings.Load();
        Assert.Equal("Liga 2026", s.LastProfile);
        Assert.Equal("Liga 2026", s.DefaultProfiles["ACC"]);
    }

    [Fact]
    public void Delete_backs_up_and_clears_settings_references()
    {
        Seed("Liga");
        SeedControllerData("Liga");
        Settings.Save(new AppSettings { LastProfile = "Liga", DefaultProfiles = Defaults("ACC", "Liga") });

        Manager.Delete("Liga");

        Assert.False(Profiles.Exists("Liga"));
        Assert.False(Controllers.Exists("Liga"));
        Assert.Single(Directory.GetFiles(Path.Combine(Backups, "deleted", "profiles", "Liga"), "*.json"));
        Assert.Single(Directory.GetFiles(Path.Combine(Backups, "deleted", "controllerdata", "Liga"), "*.json"));
        var s = Settings.Load();
        Assert.Null(s.LastProfile);
        Assert.False(s.DefaultProfiles.ContainsKey("ACC"));
    }

    [Fact]
    public void Running_profile_cannot_be_deleted_or_renamed()
    {
        Seed("Liga");
        Running = "Liga";

        Assert.Throws<ProfileInUseException>(() => Manager.Delete("Liga"));
        Assert.Throws<ProfileInUseException>(() => Manager.Rename("Liga", "X"));
        Assert.True(Profiles.Exists("Liga"));
    }

    [Fact]
    public void Default_settings_cannot_be_deleted_or_renamed()
    {
        Assert.Equal(ProfileNameProblem.Reserved,
            Assert.Throws<ProfileNameException>(() => Manager.Delete("defaultSettings")).Problem);
        Assert.Throws<ProfileNameException>(() => Manager.Rename("defaultSettings", "X"));
        Assert.True(Profiles.Exists("defaultSettings"));
    }

    [Theory]
    [InlineData("defaultSettings", ProfileNameProblem.Reserved)]
    [InlineData("a/b", ProfileNameProblem.InvalidCharacters)]
    [InlineData("liga", ProfileNameProblem.Duplicate)]
    [InlineData(" ", ProfileNameProblem.Empty)]
    [InlineData("x.", ProfileNameProblem.InvalidCharacters)]
    public void Bad_or_duplicate_names_are_rejected(string name, ProfileNameProblem problem)
    {
        Seed("Liga");
        Assert.Equal(problem, Assert.Throws<ProfileNameException>(() => Manager.Create(name, null)).Problem);
    }

    [Fact]
    public void Polish_letters_and_spaces_are_allowed()
    {
        Manager.Create("Wyścig ligowy", null);
        Assert.True(Profiles.Exists("Wyścig ligowy"));
    }

    [Fact]
    public void Create_without_source_copies_default_settings()
    {
        Manager.Create("Nowy", null);
        Assert.True(JsonNode.DeepEquals(Profiles.Read("defaultSettings"), Profiles.Read("Nowy")));
        Assert.False(Controllers.Exists("Nowy"));
    }

    [Fact]
    public void Duplicate_copies_profile_and_controller_data()
    {
        Seed("Liga");
        SeedControllerData("Liga");

        Manager.Duplicate("Liga", "Liga kopia");

        Assert.True(JsonNode.DeepEquals(Profiles.Read("Liga"), Profiles.Read("Liga kopia")));
        Assert.True(Controllers.Exists("Liga kopia"));
        Assert.True(Profiles.Exists("Liga"));
    }

    [Fact]
    public void Rename_to_a_different_case_of_the_same_name_is_allowed()
    {
        Seed("liga");
        Manager.Rename("liga", "Liga");
        Assert.Contains("Liga", Manager.List());
    }

    [Fact]
    public void Default_profile_per_game_is_stored_and_dropped_when_missing()
    {
        Seed("Liga");
        Manager.SetDefault("ACC", "Liga");
        Assert.Equal("Liga", Manager.DefaultFor("ACC"));

        File.Delete(Path.Combine(ProfilesFolder, "Liga.json")); // deleted outside PitChief
        Assert.Null(Manager.DefaultFor("ACC"));

        Manager.SetDefault("ACC", null);
        Assert.False(Settings.Load().DefaultProfiles.ContainsKey("ACC"));
    }

    [Fact]
    public void WriteOverrides_returns_the_backup_of_the_previous_file()
    {
        Seed("Liga");
        var one = new Dictionary<string, JsonNode?> { ["x"] = JsonValue.Create(2) };

        var backup = Profiles.WriteOverrides("Liga", one);

        Assert.True(File.Exists(backup));
        Assert.Equal(1, (int)JsonNode.Parse(File.ReadAllText(backup!))!["userSettings"]!["x"]!);
        Assert.Null(Profiles.WriteOverrides("Liga", one));
    }

    [Fact]
    public void RestoreBackup_brings_the_old_file_back_and_backs_up_the_current_one()
    {
        Seed("Liga");
        var backup = Profiles.WriteOverrides("Liga", new Dictionary<string, JsonNode?> { ["x"] = JsonValue.Create(2) })!;
        _clock.Advance(TimeSpan.FromSeconds(1));

        var second = Profiles.RestoreBackup("Liga", backup);

        Assert.Equal(1, (int)Profiles.Read("Liga")["userSettings"]!["x"]!);
        Assert.Equal(2, (int)JsonNode.Parse(File.ReadAllText(second!))!["userSettings"]!["x"]!);
        Assert.Equal(second, Profiles.LatestBackup("Liga"));
    }

    [Fact]
    public void LatestBackup_is_null_without_backups() => Assert.Null(Profiles.LatestBackup("Liga"));

    [Fact]
    public void Leftover_controller_data_of_the_new_name_is_backed_up_and_replaced_on_rename()
    {
        Seed("Liga");
        SeedControllerData("Liga");
        File.WriteAllText(Path.Combine(ControllerFolder, "Liga 2026.json"), """{ "devices": [], "buttonAssignments": [] }""");
        Settings.Save(new AppSettings { LastProfile = "Liga" });

        Manager.Rename("Liga", "Liga 2026");

        Assert.NotEmpty(Controllers.Read("Liga 2026").Devices); // the real buttons moved with the profile
        Assert.Equal("Liga 2026", Settings.Load().LastProfile);
        Assert.Single(Directory.GetFiles(Path.Combine(Backups, "deleted", "controllerdata", "Liga 2026"), "*.json"));
    }

    [Fact]
    public void New_profile_does_not_pick_up_leftover_controller_data()
    {
        File.WriteAllText(Path.Combine(ControllerFolder, "Nowy.json"), """{ "devices": [ { "guid": "x" } ], "buttonAssignments": [] }""");

        Manager.Create("Nowy", null);

        Assert.False(Controllers.Exists("Nowy"));
        Assert.Single(Directory.GetFiles(Path.Combine(Backups, "deleted", "controllerdata", "Nowy"), "*.json"));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("Com1")]
    [InlineData("LPT9")]
    [InlineData("aux.liga")]
    public void Windows_device_names_are_reserved(string name)
        => Assert.Equal(ProfileNameProblem.Reserved, Assert.Throws<ProfileNameException>(() => Manager.Create(name, null)).Problem);

    [Fact]
    public void Backup_of_a_deleted_profile_survives_reusing_its_name()
    {
        Seed("Liga", """{ "userSettings": { "x": "stara" } }""");
        Manager.Delete("Liga");

        Manager.Create("Liga", null);
        for (var i = 0; i < 12; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            Profiles.WriteOverrides("Liga", new Dictionary<string, JsonNode?> { ["x"] = JsonValue.Create(i) });
        }

        var deleted = Assert.Single(Directory.GetFiles(Path.Combine(Backups, "deleted", "profiles", "Liga"), "*.json"));
        Assert.Equal("stara", (string)JsonNode.Parse(File.ReadAllText(deleted))!["userSettings"]!["x"]!);
    }
}
