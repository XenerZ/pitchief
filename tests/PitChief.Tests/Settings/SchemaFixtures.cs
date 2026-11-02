using PitChief.Settings.Schema;

namespace PitChief.Tests.Settings;

/// <summary>Paths of the copied CrewChief files and a tiny hand-written schema for catalog tests.</summary>
internal static class SchemaFixtures
{
    public static string Path(string relative) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", relative);

    public static string ExeConfig => Path("CrewChief/CrewChiefV4.exe.config");

    public const string EmptyOverrides = """{ "settings": {}, "actions": {} }""";

    public const string MinimalGenerated = """
        {
          "settings": {
            "acc_spotter_car_length": { "type": "float", "default": 5.0, "games": [ "ACC" ], "descriptionEn": "Car length." },
            "enable_shared_memory": { "type": "bool", "default": false, "games": [], "descriptionEn": "" },
            "tts_setting_listprop": { "type": "enum", "default": "NEVER", "games": [], "descriptionEn": "How often TTS is used." }
          }
        }
        """;

    public static SchemaCatalog Minimal(string overrides = EmptyOverrides) => SchemaCatalog.FromJson(MinimalGenerated, overrides);
}
