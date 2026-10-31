using System.Text.Json.Nodes;
using PitChief.Settings;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Settings;

public sealed class ProfileStoreTests : IDisposable
{
    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "Profiles", "defaultSettings.json");

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    private readonly FakeClock _clock = new();
    private readonly string _profiles;
    private readonly string _backups;
    private readonly ProfileStore _store;

    public ProfileStoreTests()
    {
        _profiles = Path.Combine(_root, "Profiles");
        _backups = Path.Combine(_root, "backups");
        Directory.CreateDirectory(_profiles);
        File.Copy(FixturePath, Path.Combine(_profiles, "defaultSettings.json"));
        _store = new ProfileStore(_profiles, _backups, _clock);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string ProfilePath(string name) => Path.Combine(_profiles, name + ".json");

    private string BackupFolder(string name) => Path.Combine(_backups, "profiles", name);

    private int BackupCount(string name)
        => Directory.Exists(BackupFolder(name)) ? Directory.GetFiles(BackupFolder(name)).Length : 0;

    private static JsonObject UserSettings(JsonObject profile) => profile["userSettings"]!.AsObject();

    [Fact]
    public void Read_then_Write_is_semantically_identical()
    {
        var original = JsonNode.Parse(File.ReadAllText(ProfilePath("defaultSettings")))!;

        var profile = _store.Read("defaultSettings");
        _store.Write("defaultSettings", profile);
        var after = JsonNode.Parse(File.ReadAllText(ProfilePath("defaultSettings")))!;

        Assert.True(JsonNode.DeepEquals(original, after));
        Assert.Equal(
            original["userSettings"]!.AsObject().Select(p => p.Key),
            after["userSettings"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void ApplyOverrides_changes_only_given_keys_and_keeps_descriptions()
    {
        var before = UserSettings(_store.Read("defaultSettings"));
        var descriptionBefore = before["#update_interval"]!.GetValue<string>();
        var countBefore = before.Count;

        var written = _store.ApplyOverrides("defaultSettings", new Dictionary<string, JsonNode?>
        {
            ["run_immediately"] = JsonValue.Create(true),
            ["update_interval"] = JsonValue.Create(50),
        });

        var after = UserSettings(_store.Read("defaultSettings"));
        Assert.True(written);
        Assert.True(after["run_immediately"]!.GetValue<bool>());
        Assert.Equal(50, after["update_interval"]!.GetValue<int>());
        Assert.Equal(descriptionBefore, after["#update_interval"]!.GetValue<string>());
        Assert.Equal(countBefore, after.Count);
    }

    [Fact]
    public void ApplyOverrides_returns_false_and_does_not_write_when_values_already_match()
    {
        var overrides = new Dictionary<string, JsonNode?>
        {
            ["run_immediately"] = JsonValue.Create(true),
            ["update_interval"] = JsonValue.Create(50),
        };
        Assert.True(_store.ApplyOverrides("defaultSettings", overrides));
        var backupsAfterFirst = BackupCount("defaultSettings");
        _clock.Advance(TimeSpan.FromSeconds(1));

        var second = _store.ApplyOverrides("defaultSettings", overrides);

        Assert.False(second);
        Assert.Equal(backupsAfterFirst, BackupCount("defaultSettings"));
    }

    [Fact]
    public void ApplyOverrides_preserves_external_edits()
    {
        // Simulates the user changing the profile in the original CrewChief window.
        var path = ProfilePath("defaultSettings");
        var external = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        external["userSettings"]!["enable_spotter"] = false;
        File.WriteAllText(path, external.ToJsonString());

        _store.ApplyOverrides("defaultSettings", new Dictionary<string, JsonNode?>
        {
            ["run_immediately"] = JsonValue.Create(true),
        });

        var after = UserSettings(_store.Read("defaultSettings"));
        Assert.False(after["enable_spotter"]!.GetValue<bool>());
        Assert.True(after["run_immediately"]!.GetValue<bool>());
    }

    [Fact]
    public void ApplyOverrides_creates_userSettings_when_missing()
    {
        File.WriteAllText(ProfilePath("Empty"), "{}");

        var written = _store.ApplyOverrides("Empty", new Dictionary<string, JsonNode?>
        {
            ["run_immediately"] = JsonValue.Create(true),
        });

        Assert.True(written);
        Assert.True(UserSettings(_store.Read("Empty"))["run_immediately"]!.GetValue<bool>());
    }

    [Fact]
    public void Write_creates_backup_of_current_file_and_none_for_new_file()
    {
        var profile = _store.Read("defaultSettings");

        _store.Write("Brand New", profile);
        Assert.Equal(0, BackupCount("Brand New"));

        _store.Write("defaultSettings", profile);
        var backup = Assert.Single(Directory.GetFiles(BackupFolder("defaultSettings")));
        Assert.Equal("20260101-000000-000.json", Path.GetFileName(backup));
        Assert.Equal(File.ReadAllText(FixturePath), File.ReadAllText(backup));
    }

    [Fact]
    public void Write_keeps_at_most_10_backups_per_profile()
    {
        var profile = _store.Read("defaultSettings");

        for (var i = 0; i < 12; i++)
        {
            _store.Write("defaultSettings", profile);
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        var files = Directory.GetFiles(BackupFolder("defaultSettings"))
            .Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(10, files.Length);
        // 12 writes -> 12 backups; the 2 oldest (seconds 0 and 1) are gone.
        Assert.Equal("20260101-000002-000.json", files[0]);
        Assert.Equal("20260101-000011-000.json", files[^1]);
    }

    [Fact]
    public void Writes_in_the_same_millisecond_never_overwrite_a_backup()
    {
        var original = File.ReadAllText(ProfilePath("defaultSettings"));

        // ProfileLaunchStep and BridgeLaunchStep both write the profile within one launch.
        _store.ApplyOverrides("defaultSettings", new Dictionary<string, JsonNode?> { ["run_immediately"] = true });
        var afterFirst = File.ReadAllText(ProfilePath("defaultSettings"));
        _store.ApplyOverrides("defaultSettings", new Dictionary<string, JsonNode?> { ["enable_mqtt_telemetry"] = true });

        var backups = Directory.GetFiles(BackupFolder("defaultSettings")).Select(File.ReadAllText).ToArray();
        Assert.Equal(2, backups.Length);
        Assert.Contains(original, backups); // the pre-PitChief state survives
        Assert.Contains(afterFirst, backups);
    }

    [Fact]
    public void Same_millisecond_backups_beyond_10_drop_the_oldest()
    {
        var original = File.ReadAllText(ProfilePath("defaultSettings"));
        var profile = _store.Read("defaultSettings");
        profile["userSettings"]!["marker"] = 0;
        _store.Write("defaultSettings", profile); // backup #1: the original file

        for (var i = 1; i <= 10; i++)
        {
            profile["userSettings"]!["marker"] = i;
            _store.Write("defaultSettings", profile); // backup of the file with marker i - 1
        }

        var backups = Directory.GetFiles(BackupFolder("defaultSettings")).Select(File.ReadAllText).ToArray();
        Assert.Equal(10, backups.Length);
        Assert.DoesNotContain(original, backups); // the oldest of 11 is the one dropped
        Assert.Contains(backups, b => b.Contains("\"marker\": 9", StringComparison.Ordinal));
        Assert.Contains(backups, b => b.Contains("\"marker\": 0", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_corrupt_profile_throws_and_leaves_file_untouched()
    {
        File.WriteAllText(ProfilePath("Broken"), "{");

        var ex = Assert.Throws<ProfileCorruptException>(() => _store.Read("Broken"));

        Assert.Equal("Broken", ex.Name);
        Assert.Equal(ProfilePath("Broken"), ex.Path);
        Assert.Equal("{", File.ReadAllText(ProfilePath("Broken")));
    }

    [Fact]
    public void Read_non_object_root_throws_ProfileCorruptException()
    {
        File.WriteAllText(ProfilePath("Array"), "[1,2]");

        Assert.Throws<ProfileCorruptException>(() => _store.Read("Array"));
    }

    [Fact]
    public void ListProfiles_returns_names_without_extension_sorted()
    {
        var folder = Path.Combine(_root, "List");
        Directory.CreateDirectory(Path.Combine(folder, "ControllerData"));
        File.WriteAllText(Path.Combine(folder, "LMU.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "Assetto.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "ControllerData", "x.json"), "{}");
        var store = new ProfileStore(folder, _backups, _clock);

        Assert.Equal(new[] { "Assetto", "LMU" }, store.ListProfiles());
    }

    [Fact]
    public void ListProfiles_returns_empty_when_folder_missing()
    {
        var store = new ProfileStore(Path.Combine(_root, "nope"), _backups, _clock);

        Assert.Empty(store.ListProfiles());
    }

    [Theory]
    [InlineData("..\\evil")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("")]
    public void Invalid_profile_names_are_rejected(string name)
    {
        Assert.Throws<ArgumentException>(() => _store.Read(name));
        Assert.Throws<ArgumentException>(() => _store.Write(name, new JsonObject()));
    }

    [Fact]
    public void Polish_characters_and_spaces_in_profile_name_and_values_survive()
    {
        var profile = new JsonObject
        {
            ["userSettings"] = new JsonObject { ["#k"] = "Zażółć gęślą jaźń\r\n" },
        };

        _store.Write("Wyścig liga", profile);

        var text = File.ReadAllText(ProfilePath("Wyścig liga"));
        Assert.Contains("Zażółć gęślą jaźń", text);
        Assert.True(JsonNode.DeepEquals(profile, _store.Read("Wyścig liga")));
    }
}
