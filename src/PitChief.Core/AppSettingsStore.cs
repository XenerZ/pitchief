using System.Text.Json;

namespace PitChief.Core;

public sealed class AppSettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    /// <summary>Returns the stored settings, or defaults when the file is missing or corrupt.</summary>
    public AppSettings Load()
    {
        if (!File.Exists(path)) return new AppSettings();

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // Corrupt settings must never block startup; fall back to defaults.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
        => AtomicFile.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
}
