using System.Globalization;
using System.Text.Json.Nodes;
using PitChief.Settings.Schema;

namespace PitChief.Tests.Settings;

public sealed class SchemaCatalogTests
{
    [Fact]
    public void Reads_all_558_settings_with_raw_values()
    {
        var defaults = ExeConfigReader.ReadDefaults(SchemaFixtures.ExeConfig);

        Assert.Equal(558, defaults.Count);
        Assert.Equal("NEVER", defaults["tts_setting_listprop"]);
        Assert.Equal("", defaults.First(d => d.Value.Length == 0).Value);
    }

    [Fact]
    public void Missing_exe_config_throws_file_not_found()
        => Assert.Throws<FileNotFoundException>(() => ExeConfigReader.ReadDefaults(SchemaFixtures.Path("nope.config")));

    [Theory]
    [InlineData("enable_shared_memory", "True", SettingType.Bool)]
    [InlineData("acc_udp_data_port", "9000", SettingType.Int)]
    [InlineData("acc_spotter_car_length", "5.0", SettingType.Float)]
    [InlineData("tts_setting_listprop", "NEVER", SettingType.Enum)]
    [InlineData("acs_install_path", "x", SettingType.Path)]
    [InlineData("acc_launch_exe", "x", SettingType.Path)]
    [InlineData("acc_launch_params", "-applaunch 805550", SettingType.String)]
    public void Infers_type(string key, string raw, SettingType expected)
        => Assert.Equal(expected, SettingValues.InferType(key, raw));

    [Fact]
    public void Float_default_stays_float_and_parses_invariant()
    {
        Assert.Equal(0.5, SettingValues.FromRaw("0.5", SettingType.Float)!.GetValue<double>());
        Assert.Equal("5.0", SettingValues.FromRaw("5", SettingType.Float)!.ToJsonString());
        Assert.True(SettingValues.FromRaw("True", SettingType.Bool)!.GetValue<bool>());
    }

    [Theory]
    [InlineData("acc_udp_data_port", "ACC")]
    [InlineData("rf2_enable_auto_fuel", "RF2")]
    [InlineData("lmu_enable_auto_fuel", "LMU")]
    [InlineData("launch_acc", "ACC")]
    [InlineData("f1_2019_udp_data_port", "F1_2019")]
    [InlineData("acs_install_path", "ASSETTO_64BIT")]
    public void Game_prefix_maps_to_catalog_game(string key, string game)
        => Assert.Contains(game, GameKeyPrefixes.GamesFor(key));

    [Fact]
    public void Key_without_game_prefix_applies_to_all_games()
        => Assert.Empty(GameKeyPrefixes.GamesFor("enable_shared_memory"));

    [Fact]
    public void Generator_takes_types_and_defaults_from_config_and_english_descriptions_from_profile()
    {
        var json = SchemaGenerator.Generate(SchemaFixtures.ExeConfig, SchemaFixtures.Path("Profiles/Assetto.json"));
        var settings = JsonNode.Parse(json)!.AsObject()["settings"]!.AsObject();

        Assert.Equal(558, settings.Count);
        Assert.Equal("int", (string)settings["acc_udp_data_port"]!["type"]!);
        Assert.Equal(9000, (int)settings["acc_udp_data_port"]!["default"]!);
        Assert.StartsWith("ACC network data UDP port", (string)settings["acc_udp_data_port"]!["descriptionEn"]!);
        Assert.Equal("ACC", (string)settings["acc_udp_data_port"]!["games"]![0]!);
        // "5" in exe.config, 5.0 in the profile: the profile's JSON number decides it is a float.
        Assert.Equal("float", (string)settings["acc_spotter_car_length"]!["type"]!);
    }

    [Fact]
    public void Unknown_profile_key_lands_in_new_group_typed_by_json_value()
    {
        var defs = SchemaFixtures.Minimal().ForProfile(
            JsonNode.Parse("""{ "brand_new_key": 3, "#brand_new_key": "New thing", "enable_shared_memory": true }""")!.AsObject());

        var d = Assert.Single(defs, x => x.Key == "brand_new_key");
        Assert.True(d.Unknown);
        Assert.Equal(SettingGroups.New, d.Group);
        Assert.Equal(SettingType.Int, d.Type);
        Assert.Equal("New thing", d.Description.En);
        Assert.DoesNotContain(defs, x => x.Key.StartsWith('#'));
        Assert.Contains(defs, x => x.Key == "tts_setting_listprop"); // known keys not in the profile are still settings
    }

    [Fact]
    public void Overrides_win_over_generated_values_and_missing_label_comes_from_key()
    {
        var catalog = SchemaFixtures.Minimal("""
            { "settings": { "tts_setting_listprop": { "group": "audio", "level": "core", "labelPl": "Synteza mowy",
                "options": [ { "value": "NEVER", "en": "Never", "pl": "Nigdy" } ] } },
              "actions": { "talk_to_crew_chief": { "en": "Talk to the crew chief", "pl": "Rozmowa z szefem" } } }
            """);

        var d = catalog.Find("tts_setting_listprop")!;
        Assert.Equal("audio", d.Group);
        Assert.Equal(SettingLevel.Core, d.Level);
        Assert.Equal("Synteza mowy", d.Label.Get(CultureInfo.GetCultureInfo("pl")));
        Assert.Equal("Tts setting", d.Label.En);
        Assert.Equal("Tts setting", d.Label.Get(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("Nigdy", Assert.Single(d.Options).Label.Pl);
        Assert.Equal("Rozmowa z szefem", catalog.ActionLabel("talk_to_crew_chief").Pl);
        Assert.Equal("toggle_spotter_on/off", catalog.ActionLabel("toggle_spotter_on/off").En);
    }

    [Fact]
    public void Missing_group_and_level_default_to_advanced()
    {
        var d = SchemaFixtures.Minimal().Find("enable_shared_memory")!;
        Assert.Equal("advanced", d.Group);
        Assert.Equal(SettingLevel.Advanced, d.Level);
        Assert.False(d.Managed);
    }

    [Fact]
    public void Install_defaults_replace_schema_defaults()
    {
        var catalog = SchemaFixtures.Minimal().WithInstallDefaults(new Dictionary<string, string>
        {
            ["tts_setting_listprop"] = "ALWAYS",
            ["acc_spotter_car_length"] = "4",
        });

        Assert.Equal("ALWAYS", (string)catalog.Find("tts_setting_listprop")!.Default!);
        Assert.Equal("4.0", catalog.Find("acc_spotter_car_length")!.Default!.ToJsonString());
    }

    [Fact]
    public void Applies_to_game_or_everything_when_no_game_given()
    {
        var d = SchemaFixtures.Minimal().Find("acc_spotter_car_length")!;
        Assert.True(d.AppliesTo("ACC"));
        Assert.False(d.AppliesTo("RF2"));
        Assert.True(d.AppliesTo(null));
        Assert.True(SchemaFixtures.Minimal().Find("enable_shared_memory")!.AppliesTo("RF2"));
    }

    [Fact]
    public void Embedded_schema_loads_every_installed_setting()
        => Assert.Equal(558, SchemaCatalog.LoadEmbedded().Definitions.Count);
}
