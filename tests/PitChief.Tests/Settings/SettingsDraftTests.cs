using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Core.Input;
using PitChief.Settings.Draft;
using PitChief.Settings.Schema;

namespace PitChief.Tests.Settings;

public sealed class SettingsDraftTests
{
    private const string Generated = """
        {
          "settings": {
            "acc_spotter_car_length": { "type": "float", "default": 5.0, "games": [ "ACC" ], "descriptionEn": "" },
            "spotter_volume": { "type": "float", "default": 0.5, "games": [], "descriptionEn": "" },
            "spotter_clear_delay": { "type": "int", "default": 150, "games": [], "descriptionEn": "" },
            "enable_spotter": { "type": "bool", "default": true, "games": [], "descriptionEn": "" },
            "enable_shared_memory": { "type": "bool", "default": false, "games": [], "descriptionEn": "" },
            "tts_setting_listprop": { "type": "enum", "default": "NEVER", "games": [], "descriptionEn": "" },
            "acs_install_path": { "type": "path", "default": "", "games": [], "descriptionEn": "" },
            "chief_name": { "type": "string", "default": "Jim (default)", "games": [], "descriptionEn": "" }
          }
        }
        """;

    private const string Overrides = """
        {
          "settings": {
            "spotter_volume": { "min": 0, "max": 1, "step": 0.05 },
            "spotter_clear_delay": { "min": 0, "max": 2000 },
            "enable_shared_memory": { "managed": true },
            "tts_setting_listprop": { "options": [ { "value": "NEVER", "en": "Never" }, { "value": "ANY_TIME", "en": "Any time" } ] }
          },
          "actions": {}
        }
        """;

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl");

    private static SettingsDraft Draft(string userSettings = "{}")
        => new(SchemaCatalog.FromJson(Generated, Overrides), "Liga", JsonNode.Parse(userSettings)!.AsObject());

    [Fact]
    public void Effective_value_is_draft_then_profile_then_default()
    {
        var d = Draft("""{ "spotter_clear_delay": 300 }""");

        Assert.True(d.Effective("enable_spotter")!.GetValue<bool>());
        Assert.Equal(300, d.Effective("spotter_clear_delay")!.GetValue<int>());

        d.Set("spotter_clear_delay", JsonValue.Create(400));
        Assert.Equal(400, d.Effective("spotter_clear_delay")!.GetValue<int>());
        Assert.Equal(300, d.Saved("spotter_clear_delay")!.GetValue<int>());
        Assert.True(d.IsPending("spotter_clear_delay"));
    }

    [Fact]
    public void Setting_back_to_the_saved_value_removes_the_change()
    {
        var d = Draft("""{ "spotter_volume": 0.5 }""");
        var changes = 0;
        d.Changed += () => changes++;

        d.Set("spotter_volume", JsonValue.Create(0.7));
        Assert.Equal(1, d.Count);
        d.Set("spotter_volume", JsonValue.Create(0.5));

        Assert.Equal(0, d.Count);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Changed_means_different_from_default_not_from_profile()
    {
        var d = Draft("""{ "spotter_clear_delay": 150, "enable_spotter": false }""");
        Assert.False(d.IsChanged("spotter_clear_delay"));
        Assert.True(d.IsChanged("enable_spotter"));
        Assert.False(d.IsChanged("chief_name"));
    }

    [Fact]
    public void Reset_to_default_puts_the_default_into_the_draft()
    {
        var d = Draft("""{ "spotter_clear_delay": 300 }""");
        d.ResetToDefault("spotter_clear_delay");

        Assert.Equal(150, d.Changes["spotter_clear_delay"]!.GetValue<int>());
        Assert.False(d.IsChanged("spotter_clear_delay"));
    }

    [Theory]
    [InlineData("0,5", "pl")]
    [InlineData("0.5", "pl")]
    [InlineData("0.5", "en")]
    public void Float_text_accepts_comma_and_dot(string text, string culture)
    {
        var d = Draft();
        Assert.Equal(ValidationKind.Ok, d.SetText("acc_spotter_car_length", text, CultureInfo.GetCultureInfo(culture)).Kind);
        var value = d.Effective("acc_spotter_car_length")!;
        Assert.Equal(JsonValueKind.Number, value.GetValueKind());
        Assert.Equal(0.5, value.GetValue<double>());
    }

    [Fact]
    public void Float_with_whole_value_is_written_as_float()
    {
        var d = Draft();
        d.Set("acc_spotter_car_length", JsonValue.Create(6));
        Assert.Equal("6.0", d.Changes["acc_spotter_car_length"]!.ToJsonString());
    }

    [Fact]
    public void Out_of_range_and_unknown_option_are_errors_and_do_not_enter_the_draft()
    {
        var d = Draft();

        var range = d.Set("spotter_volume", JsonValue.Create(1.5));
        var option = d.Set("tts_setting_listprop", JsonValue.Create("SOMETIMES"));
        var number = d.SetText("spotter_clear_delay", "abc", Polish);
        var fraction = d.SetText("spotter_clear_delay", "1,5", Polish);

        Assert.Equal((ValidationKind.Error, "SettingsOutOfRange"), (range.Kind, range.MessageKey));
        Assert.Equal((ValidationKind.Error, "SettingsInvalidOption"), (option.Kind, option.MessageKey));
        Assert.Equal((ValidationKind.Error, "SettingsInvalidNumber"), (number.Kind, number.MessageKey));
        Assert.Equal(ValidationKind.Error, fraction.Kind);
        Assert.Equal(0, d.Count);
    }

    [Fact]
    public void Missing_path_is_only_a_warning()
    {
        var d = Draft();
        var result = d.SetText("acs_install_path", @"Z:\no\such\folder", Polish);

        Assert.Equal((ValidationKind.Warning, "SettingsPathMissing"), (result.Kind, result.MessageKey));
        Assert.Equal(1, d.Count);
    }

    [Fact]
    public void Existing_path_with_environment_variable_is_ok()
        => Assert.Equal(ValidationKind.Ok, Draft().SetText("acs_install_path", "%WINDIR%", Polish).Kind);

    [Fact]
    public void Managed_keys_cannot_be_set()
    {
        var d = Draft();
        Assert.Equal((ValidationKind.Error, "SettingsManaged"), (d.Set("enable_shared_memory", JsonValue.Create(true)).Kind,
            d.Set("enable_shared_memory", JsonValue.Create(true)).MessageKey));
        Assert.Equal(0, d.Count);
    }

    [Fact]
    public void Unknown_profile_keys_can_be_edited_by_their_json_type()
    {
        var d = Draft("""{ "brand_new_key": 3 }""");
        Assert.Equal(ValidationKind.Ok, d.SetText("brand_new_key", "4", Polish).Kind);
        Assert.Equal(ValidationKind.Error, d.SetText("brand_new_key", "x", Polish).Kind);
        Assert.Equal(4, d.Changes["brand_new_key"]!.GetValue<long>());
    }

    [Fact]
    public void Rebase_keeps_draft_and_takes_new_saved_values()
    {
        var d = Draft("""{ "spotter_clear_delay": 300 }""");
        d.Set("spotter_clear_delay", JsonValue.Create(400));
        d.Set("enable_spotter", JsonValue.Create(false));

        d.Rebase(JsonNode.Parse("""{ "spotter_clear_delay": 300, "enable_spotter": false, "chief_name": "Mike" }""")!.AsObject());

        Assert.Equal(1, d.Count); // enable_spotter=false is now saved, so it is no longer a change
        Assert.Equal(400, d.Effective("spotter_clear_delay")!.GetValue<int>());
        Assert.Equal("Mike", d.Effective("chief_name")!.GetValue<string>());
    }

    [Fact]
    public void Count_includes_binding_changes_and_discard_clears_both()
    {
        var d = Draft();
        d.Set("enable_spotter", JsonValue.Create(false));
        d.SetBinding("talk_to_crew_chief", new ButtonPress("guid", "Wheel", 22, 3, false, 0));
        d.SetBinding("toggle_mute", null);

        Assert.Equal(3, d.Count);
        Assert.Null(d.BindingChanges["toggle_mute"]);

        d.Discard();
        Assert.Equal(0, d.Count);
    }
}
