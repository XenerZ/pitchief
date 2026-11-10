using System.Globalization;
using System.Text;
using System.Text.Json;

namespace PitChief.Voice;

/// <summary>A voice the radio can speak with: the built-in Piper voice or one made from the user's sample.</summary>
/// <param name="SampleFile">The copied sample's file name inside the voice folder (empty for the built-in voice).</param>
public sealed record VoiceInfo(string Id, string Name, string Engine, DateTimeOffset Created, bool Consent, string SampleFile)
{
    public const string BuiltInId = "builtin";
}

/// <summary>
/// The voices on disk: the built-in Piper pack next to PitChief.exe (<c>voice\&lt;lang&gt;</c>) and the user's own
/// voices, each in <c>&lt;voicesFolder&gt;\&lt;id&gt;\</c> with <c>voice.json</c>, a copy of the sample and one pack
/// folder per language (the PhrasePack format).
/// </summary>
public sealed class VoiceLibrary(string voicesFolder, string builtInFolder, TimeProvider time)
{
    public const string VoiceFile = "voice.json";
    public const string ChatterboxEngine = "chatterbox";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public event Action? Changed;

    public string VoicesFolder => voicesFolder;

    public IReadOnlyList<VoiceInfo> List()
    {
        var list = new List<VoiceInfo> { new(VoiceInfo.BuiltInId, "Piper mc_speech", "piper", DateTimeOffset.MinValue, true, "") };
        if (!Directory.Exists(voicesFolder)) return list;
        foreach (var folder in Directory.EnumerateDirectories(voicesFolder).Order(StringComparer.Ordinal))
        {
            try
            {
                if (JsonSerializer.Deserialize<VoiceInfo>(File.ReadAllText(Path.Combine(folder, VoiceFile)), Json) is { } voice
                    && voice.Id == Path.GetFileName(folder))
                    list.Add(voice);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // A broken or half-written voice is not listed.
            }
        }

        return list;
    }

    public VoiceInfo? Find(string? id) => id is null ? null : List().FirstOrDefault(v => v.Id == id);

    /// <exception cref="ArgumentException">No consent, an empty name, or a sample that is missing or not WAV/MP3.</exception>
    public VoiceInfo Add(string name, string sampleFile, bool consent)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(sampleFile);
        if (!consent) throw new ArgumentException("The voice owner's consent is required.", nameof(consent));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A name is required.", nameof(name));
        var extension = Path.GetExtension(sampleFile).ToLowerInvariant();
        if (extension is not (".wav" or ".mp3")) throw new ArgumentException("The sample must be a WAV or MP3 file.", nameof(sampleFile));
        if (!File.Exists(sampleFile)) throw new ArgumentException("The sample file does not exist.", nameof(sampleFile));

        var id = Slug(name) + "-" + Guid.NewGuid().ToString("N")[..4];
        var folder = Path.Combine(voicesFolder, id);
        Directory.CreateDirectory(folder);
        var sample = "sample" + extension;
        File.Copy(sampleFile, Path.Combine(folder, sample));
        var voice = new VoiceInfo(id, name.Trim(), ChatterboxEngine, time.GetUtcNow(), true, sample);
        File.WriteAllText(Path.Combine(folder, VoiceFile), JsonSerializer.Serialize(voice, Json));
        Changed?.Invoke();
        return voice;
    }

    public void Delete(string id)
    {
        if (id == VoiceInfo.BuiltInId) throw new InvalidOperationException("The built-in voice cannot be deleted.");
        var folder = Path.Combine(voicesFolder, id);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Changed?.Invoke();
    }

    public string VoiceFolder(string id) => id == VoiceInfo.BuiltInId ? builtInFolder : Path.Combine(voicesFolder, id);

    public string PackFolder(string id, string language) => Path.Combine(VoiceFolder(id), language);

    public bool HasPack(string id, string language) => File.Exists(Path.Combine(PackFolder(id, language), PhrasePack.ManifestFile));

    /// <summary>Lower-case ASCII, Polish letters without accents, other characters to dashes.</summary>
    private static string Slug(string name)
    {
        var plain = name.Trim().ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD);
        var slug = new StringBuilder();
        foreach (var c in plain)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') slug.Append(c);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }

        var result = slug.ToString().Trim('-');
        return result.Length == 0 ? "voice" : result;
    }
}
