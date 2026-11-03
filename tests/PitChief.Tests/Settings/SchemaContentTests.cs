using System.Text.Json.Nodes;
using PitChief.Bridge.Spotter;
using PitChief.Settings.Schema;
using PitChief.Supervisor;

namespace PitChief.Tests.Settings;

/// <summary>The shipped schema: every CrewChief setting and controller action has texts, a group and sane metadata.</summary>
public sealed class SchemaContentTests
{
    private static readonly SchemaCatalog Catalog = SchemaCatalog.LoadEmbedded();

    [Fact]
    public void Every_known_key_has_a_real_group_and_both_labels()
        => Assert.All(Catalog.Definitions, d =>
        {
            Assert.Contains(d.Group, SettingGroups.Ordered);
            Assert.NotEqual(SettingGroups.New, d.Group);
            Assert.False(string.IsNullOrWhiteSpace(d.Label.Pl), d.Key);
            Assert.False(string.IsNullOrWhiteSpace(d.Label.En), d.Key);
        });

    [Fact]
    public void Every_described_key_has_a_polish_description()
        => Assert.All(Catalog.Definitions.Where(d => d.Description.En.Length > 0),
            d => Assert.False(string.IsNullOrWhiteSpace(d.Description.Pl), d.Key));

    [Fact]
    public void Every_enum_has_options_containing_its_default()
        => Assert.All(Catalog.Definitions.Where(d => d.Type == SettingType.Enum), d =>
        {
            Assert.NotEmpty(d.Options);
            Assert.Contains(d.Options, o => o.Value == (string)d.Default!);
            Assert.All(d.Options, o => Assert.False(string.IsNullOrWhiteSpace(o.Label.Pl), d.Key + "/" + o.Value));
        });

    [Fact]
    public void Managed_keys_are_exactly_the_launch_step_keys()
        => Assert.Equal(
            ProfileLaunchStep.ManagedKeys.Concat(SpotterLaunchStep.ManagedKeys).Order(StringComparer.Ordinal),
            Catalog.Definitions.Where(d => d.Managed).Select(d => d.Key).Order(StringComparer.Ordinal));

    [Fact]
    public void Every_controller_action_has_labels()
    {
        var folder = SchemaFixtures.Path("Profiles/ControllerData");
        var actions = Directory.GetFiles(folder, "*.json")
            .SelectMany(f => JsonNode.Parse(File.ReadAllText(f))!["buttonAssignments"]!.AsArray())
            .Select(a => (string)a!["action"]!)
            .Distinct()
            .ToList();

        Assert.NotEmpty(actions);
        Assert.All(actions, a => Assert.False(string.IsNullOrWhiteSpace(Catalog.ActionLabel(a).Pl), a));
    }

    [Fact]
    public void Core_level_is_a_small_curated_set()
        => Assert.InRange(Catalog.Definitions.Count(d => d.Level == SettingLevel.Core), 40, 150);

    // CrewChief's default "1" made the generator call it an int: no slider, only 0 or 1 accepted.
    [Theory]
    [InlineData("messages_volume")]
    [InlineData("background_volume")]
    public void Volumes_are_fractions_with_a_slider(string key)
    {
        var d = Catalog.Find(key)!;
        Assert.Equal(SettingType.Float, d.Type);
        Assert.Equal(0, d.Min);
        Assert.Equal(1, d.Max);
    }

    [Fact]
    public void Ranges_contain_the_default()
        => Assert.All(Catalog.Definitions.Where(d => d.Min is not null && d.Max is not null && d.Default is JsonValue), d =>
            Assert.InRange(d.Default!.GetValue<double>(), d.Min!.Value, d.Max!.Value));

    [Theory]
    [InlineData("pcars32_launch_exe", "PCARS_32BIT")]
    [InlineData("pcars64_launch_exe", "PCARS_64BIT")]
    [InlineData("dirt_rally_2_udp_data_port", "DIRT_2")]
    public void Remaining_game_tokens_map_to_their_game(string key, string game)
        => Assert.Equal([game], GameKeyPrefixes.GamesFor(key));
}
