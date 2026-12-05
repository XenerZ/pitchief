using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PitChief.Voice;

/// <summary>A voice the radio can speak with: the built-in Piper voice or one made from the user's sample.</summary>
/// <param name="SampleFile">The copied sample's file name inside the voice folder (empty for the built-in voice and an imported one).</param>
public sealed record VoiceInfo(string Id, string Name, string Engine, DateTimeOffset Created, bool Consent, string SampleFile)
{
    public const string BuiltInId = "builtin";

    /// <summary>How often the voice says its own phrases (S4a3); a voice.json without it reads as Sometimes.</summary>
    public Chattiness Chattiness { get; init; } = Chattiness.Sometimes;

    /// <summary>The voice's own phrases, in the order the user wrote them.</summary>
    public IReadOnlyList<CustomPhrase> CustomPhrases { get; init; } = [];

    /// <summary>The n of the next <c>custom/&lt;n&gt;</c>: a number is never given twice, so an old recording never answers for a new text.</summary>
    public int NextPhraseNumber { get; init; } = 1;

    /// <summary>Recordings can be made for it: an own voice with its sample (not one imported from a package).</summary>
    [JsonIgnore]
    public bool CanGenerate => Id != BuiltInId && SampleFile.Length > 0;
}

/// <summary>
/// The voices on disk: the built-in Piper pack next to PitChief.exe (<c>voice\&lt;lang&gt;</c>) and the user's own
/// voices, each in <c>&lt;voicesFolder&gt;\&lt;id&gt;\</c> with <c>voice.json</c>, a copy of the sample and one pack
/// folder per language (the PhrasePack format).
/// </summary>
public sealed partial class VoiceLibrary(string voicesFolder, string builtInFolder, TimeProvider time)
{
    public const string VoiceFile = "voice.json";
    public const string ChatterboxEngine = "chatterbox";

    public const int MaxPhrases = 50;
    public const int MaxPhraseLength = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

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

    /// <summary>
    /// Replaces a voice's own phrases and chattiness. New phrases (empty id) get the next <c>custom/&lt;n&gt;</c>; the
    /// recordings and manifest entries of phrases no longer listed are removed from every language folder.
    /// </summary>
    /// <exception cref="ArgumentException">Empty or too long text, a follow-up without a moment, or too many phrases.</exception>
    /// <exception cref="InvalidOperationException">The built-in voice, or a voice that does not exist.</exception>
    public VoiceInfo SavePhrases(string id, Chattiness chattiness, IReadOnlyList<CustomPhrase> phrases)
    {
        ArgumentNullException.ThrowIfNull(phrases);
        if (id == VoiceInfo.BuiltInId) throw new InvalidOperationException("The built-in voice has no own phrases.");
        var voice = Find(id) ?? throw new InvalidOperationException($"No voice {id}.");
        if (phrases.Count > MaxPhrases) throw new ArgumentException($"At most {MaxPhrases} phrases.", nameof(phrases));

        var next = voice.NextPhraseNumber;
        var saved = new List<CustomPhrase>();
        foreach (var phrase in phrases)
        {
            var text = phrase.Text?.Trim() ?? "";
            if (text.Length == 0) throw new ArgumentException("A phrase cannot be empty.", nameof(phrases));
            if (text.Length > MaxPhraseLength) throw new ArgumentException($"A phrase has at most {MaxPhraseLength} characters.", nameof(phrases));
            var moments = phrase.Kind == CustomPhraseKind.FollowUp ? phrase.Moments.Distinct().ToList() : [];
            if (phrase.Kind == CustomPhraseKind.FollowUp && moments.Count == 0)
                throw new ArgumentException("A follow-up needs at least one moment.", nameof(phrases));
            // Clamped, not refused: phrases saved with an earlier, wider range must still save (e.g. with a new chattiness).
            var speed = double.IsNaN(phrase.Speed) ? CustomPhrase.DefaultSpeed : Math.Clamp(phrase.Speed, CustomPhrase.MinSpeed, CustomPhrase.MaxSpeed);
            var expression = double.IsNaN(phrase.Expression)
                ? CustomPhrase.DefaultExpression
                : Math.Clamp(phrase.Expression, CustomPhrase.MinExpression, CustomPhrase.MaxExpression);
            var phraseId = string.IsNullOrEmpty(phrase.Id) ? CustomPhrase.IdPrefix + next++.ToString(CultureInfo.InvariantCulture) : phrase.Id;
            saved.Add(phrase with { Id = phraseId, Text = text, Moments = moments, Speed = speed, Expression = expression });
        }

        // Without its sample nothing can be generated again: an imported voice keeps what its phrases say.
        if (!voice.CanGenerate && (saved.Count != voice.CustomPhrases.Count
                                   || saved.Zip(voice.CustomPhrases).Any(p => p.First.Id != p.Second.Id || p.First.SoundsDifferentFrom(p.Second))))
            throw new InvalidOperationException("The phrases of an imported voice cannot be changed.");

        // A removed phrase, and an edited one: its old recording must never answer for the new text or delivery (it is generated again).
        var now = saved.ToDictionary(p => p.Id, StringComparer.Ordinal);
        foreach (var old in voice.CustomPhrases.Where(p => !now.TryGetValue(p.Id, out var kept) || kept.SoundsDifferentFrom(p))) RemoveRecordings(id, old.Id);

        var updated = voice with { Chattiness = chattiness, CustomPhrases = saved, NextPhraseNumber = next };
        var file = Path.Combine(VoiceFolder(id), VoiceFile);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(updated, Json));
        File.Move(temp, file, overwrite: true);
        Changed?.Invoke();
        return updated;
    }

    // A phrase's recordings (every variant) and manifest entry, in every language folder of the voice.
    private void RemoveRecordings(string voiceId, string phraseId)
    {
        var first = PhrasePack.FileName(phraseId, 1);
        var pattern = first[..first.LastIndexOf("__", StringComparison.Ordinal)] + "__*.wav";
        foreach (var pack in Directory.EnumerateDirectories(VoiceFolder(voiceId)))
        {
            foreach (var recording in Directory.EnumerateFiles(pack, pattern)) File.Delete(recording);
            var manifest = Path.Combine(pack, PhrasePack.ManifestFile);
            if (!File.Exists(manifest)) continue;
            try
            {
                if (JsonNode.Parse(File.ReadAllText(manifest)) is not JsonObject root || root["phrases"] is not JsonArray entries) continue;
                foreach (var entry in entries.Where(e => (string?)e?["id"] == phraseId).ToList()) entries.Remove(entry);
                var temp = manifest + ".tmp";
                File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, manifest, overwrite: true);
            }
            catch (JsonException)
            {
                // A broken manifest is rebuilt by the next generation of that pack.
            }
        }
    }

    public string VoiceFolder(string id) => id == VoiceInfo.BuiltInId ? builtInFolder : Path.Combine(voicesFolder, id);

    public string PackFolder(string id, string language) => Path.Combine(VoiceFolder(id), language);

    /// <summary>The pack has recordings the radio can say: generation may still go on (the rules' phrases come first).</summary>
    public bool HasRecordings(string id, string language) => File.Exists(Path.Combine(PackFolder(id, language), PhrasePack.ManifestFile));

    /// <summary>The pack is finished (no <see cref="PhrasePack.PartialFile"/>): shown as done, can be shared.</summary>
    public bool HasPack(string id, string language) =>
        File.Exists(Path.Combine(PackFolder(id, language), PhrasePack.ManifestFile)) && !File.Exists(Path.Combine(PackFolder(id, language), PhrasePack.PartialFile));

    /// <summary>
    /// Writes the voice's packs of <paramref name="languages"/> and its own phrases in them to a <c>.pcvoice</c> package
    /// (<see cref="VoicePackageFile"/>). Never the sample.
    /// </summary>
    /// <exception cref="InvalidOperationException">The built-in voice, a voice that does not exist, or a language without a pack.</exception>
    public void ExportPackage(string id, IReadOnlyList<string> languages, string file, IProgress<double>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(languages);
        if (id == VoiceInfo.BuiltInId) throw new InvalidOperationException("The built-in voice cannot be shared.");
        var voice = Find(id) ?? throw new InvalidOperationException($"No voice {id}.");
        if (languages.Count == 0 || languages.Any(l => !HasPack(id, l))) throw new InvalidOperationException("Only generated languages can be shared.");

        var shared = voice with { Id = "", SampleFile = "", CustomPhrases = [.. voice.CustomPhrases.Where(p => languages.Contains(p.Language))] };
        var recordings = languages
            .SelectMany(language => Directory.EnumerateFiles(PackFolder(id, language)).Order(StringComparer.Ordinal)
                .Select(path => (Name: language + "/" + Path.GetFileName(path), Path: path)))
            .Where(e => PackageEntry().IsMatch(e.Name))   // not .raw.wav or .tmp leftovers
            .Select(e => (e.Name, e.Path, Length: new FileInfo(e.Path).Length))
            .ToList();
        var total = Math.Max(1, recordings.Sum(e => e.Length));
        VoicePackageFile.Write(file, Entries());
        progress?.Report(1);

        // An entry is asked for once the one before it is written: the bytes so far tell how far the package is.
        IEnumerable<(string, Stream)> Entries()
        {
            yield return (VoiceFile, new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(shared, Json)));
            long written = 0;
            var told = -1;
            foreach (var (name, path, length) in recordings)
            {
                var percent = (int)(written * 100 / total);
                if (percent != told) progress?.Report((told = percent) / 100.0);
                yield return (name, File.OpenRead(path));
                written += length;
            }
        }
    }

    /// <summary>
    /// Adds the voice in a <c>.pcvoice</c> package as a new voice without a sample (<see cref="VoiceInfo.CanGenerate"/>
    /// false). It is unpacked into a staging folder and moved into place only when complete.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a package, changed or damaged, or without a name or a language.</exception>
    public VoiceInfo ImportPackage(string file)
    {
        var staging = Path.Combine(voicesFolder, ".import-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            VoicePackageFile.Read(file, staging, PackageEntry().IsMatch);
            VoiceInfo? read;
            try
            {
                read = JsonSerializer.Deserialize<VoiceInfo>(File.ReadAllText(Path.Combine(staging, VoiceFile)), Json);
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                throw new InvalidDataException("The voice package has no readable voice.json.", e);
            }

            var languages = Directory.GetDirectories(staging).Select(Path.GetFileName).Where(l => File.Exists(Path.Combine(staging, l!, PhrasePack.ManifestFile))).ToList();
            if (read is null || string.IsNullOrWhiteSpace(read.Name) || languages.Count == 0)
                throw new InvalidDataException("The voice package has no name or no language.");

            var id = Slug(read.Name) + "-" + Guid.NewGuid().ToString("N")[..4];
            var phrases = (read.CustomPhrases ?? []).Where(p => p.Id.StartsWith(CustomPhrase.IdPrefix, StringComparison.Ordinal) && languages.Contains(p.Language))
                .Take(MaxPhrases).ToList();
            var voice = new VoiceInfo(id, read.Name.Trim(), ChatterboxEngine, read.Created, true, "")
            {
                Chattiness = read.Chattiness,
                CustomPhrases = phrases,
                NextPhraseNumber = read.NextPhraseNumber,
            };
            File.WriteAllText(Path.Combine(staging, VoiceFile), JsonSerializer.Serialize(voice, Json));
            Directory.Move(staging, Path.Combine(voicesFolder, id));
            Changed?.Invoke();
            return voice;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    // What a package may hold: voice.json, and per language its manifest and recordings.
    [GeneratedRegex(@"^(voice\.json|[a-z]{2}/(phrases\.json|[A-Za-z0-9_-]+\.wav))$")]
    private static partial Regex PackageEntry();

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
