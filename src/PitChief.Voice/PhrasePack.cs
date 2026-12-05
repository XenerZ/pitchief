using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PitChief.Core.Radio;

namespace PitChief.Voice;

/// <summary>One recorded clip. <paramref name="File"/> is the full path of its WAV file.</summary>
public sealed record PhraseClip(string Id, string Text, string File, int DurationMs);

/// <summary>
/// The recorded voice: <c>phrases.json</c> plus WAV files in one folder (<c>voice/&lt;language&gt;</c>). An id may have
/// several recordings (CrewChief's variants): one is picked at random each time. A call is spoken whole or not at
/// all: if one of its ids has no recording, <see cref="Resolve"/> gives null and logs once per id.
/// </summary>
public sealed class PhrasePack
{
    public const string ManifestFile = "phrases.json";

    /// <summary>Lies next to the manifest while the pack is being generated: the manifest is saved along the way, so it alone does not mean done.</summary>
    public const string PartialFile = "phrases.partial";

    private const string Separator = "__";

    private readonly IReadOnlyDictionary<string, PhraseClip[]> _clips;
    private readonly HashSet<string> _missing;
    private readonly ILogger? _logger;
    private readonly Random _random;
    private readonly ConcurrentDictionary<string, bool> _logged = new();

    private PhrasePack(string language, int sampleRate, IReadOnlyDictionary<string, PhraseClip[]> clips, HashSet<string> missing, ILogger? logger, Random random)
    {
        Language = language;
        SampleRate = sampleRate;
        _clips = clips;
        _missing = missing;
        _logger = logger;
        _random = random;
    }

    /// <summary>No voice at all (no folder, or a broken manifest).</summary>
    public static PhrasePack Empty { get; } = new("", 0, new Dictionary<string, PhraseClip[]>(), [], null, Random.Shared);

    public string Language { get; }

    public int SampleRate { get; }

    /// <summary>Every recording in the manifest has its file (an empty pack is not complete).</summary>
    public bool IsComplete => _clips.Count > 0 && _missing.Count == 0;

    /// <summary>Ids in the manifest with at least one recording whose file is missing.</summary>
    public IReadOnlyList<string> Missing => [.. _missing.Order(StringComparer.Ordinal)];

    /// <summary>Every id the pack can say.</summary>
    public IReadOnlyCollection<string> Ids => [.. _clips.Keys];

    /// <summary>The WAV file name of an id's variant: <c>fuel/one_lap_fuel</c>, 2 → <c>fuel__one_lap_fuel__2.wav</c>.</summary>
    public static string FileName(string id, int variant)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.Replace("/", Separator, StringComparison.Ordinal) + Separator + variant.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".wav";
    }

    /// <summary>The id a file of <see cref="FileName"/> belongs to (the folder and the variant dropped).</summary>
    public static string IdOfFile(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var cut = stem.LastIndexOf(Separator, StringComparison.Ordinal);
        if (cut > 0 && int.TryParse(stem.AsSpan(cut + Separator.Length), out _)) stem = stem[..cut];
        return stem.Replace(Separator, "/", StringComparison.Ordinal);
    }

    public static PhrasePack Load(string folder, ILogger logger, Random? random = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var manifestPath = Path.Combine(folder, ManifestFile);
        Manifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("No usable voice pack in {Folder}: {Reason}", folder, e.Message);
            return Empty;
        }

        if (manifest?.Phrases is not { } phrases)
        {
            logger.LogWarning("No usable voice pack in {Folder}: empty manifest", folder);
            return Empty;
        }

        var clips = new Dictionary<string, List<PhraseClip>>(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in phrases.Where(p => !string.IsNullOrEmpty(p.Id) && !string.IsNullOrEmpty(p.File)))
        {
            var file = Path.Combine(folder, p.File!);
            if (!File.Exists(file))
            {
                missing.Add(p.Id!);
                continue;
            }

            if (!clips.TryGetValue(p.Id!, out var list)) clips[p.Id!] = list = [];
            list.Add(new PhraseClip(p.Id!, p.Text ?? "", file, p.DurationMs));
        }

        return new PhrasePack(manifest.Language ?? "", manifest.SampleRate,
            clips.ToDictionary(c => c.Key, c => c.Value.ToArray(), StringComparer.Ordinal), missing, logger, random ?? Random.Shared);
    }

    /// <summary>The clips that say <paramref name="call"/>, in order, a random variant of each; null when one is missing.</summary>
    public IReadOnlyList<PhraseClip>? Resolve(RadioCall call) => Resolve(call, log: true);

    /// <summary>As <see cref="Resolve"/>, without logging what is missing (a pack still being generated).</summary>
    public IReadOnlyList<PhraseClip>? TryResolve(RadioCall call) => Resolve(call, log: false);

    private IReadOnlyList<PhraseClip>? Resolve(RadioCall call, bool log)
    {
        ArgumentNullException.ThrowIfNull(call);
        var result = new List<PhraseClip>();
        foreach (var id in call.Parts.SelectMany(p => NumberGrammar.Clips(p, Language)))
        {
            if (_clips.TryGetValue(id, out var variants))
            {
                lock (_random) result.Add(variants[_random.Next(variants.Length)]);
                continue;
            }

            if (log && _logger is not null && _logged.TryAdd(id, true))
                _logger.LogWarning("Voice pack {Language} has no clip {Id}; the call is skipped", Language, id);
            return null;
        }

        return result.Count > 0 ? result : null;
    }

    private sealed record Manifest(
        [property: JsonPropertyName("version")] int Version,
        [property: JsonPropertyName("language")] string? Language,
        [property: JsonPropertyName("voice")] string? Voice,
        [property: JsonPropertyName("sampleRate")] int SampleRate,
        [property: JsonPropertyName("phrases")] IReadOnlyList<ManifestPhrase>? Phrases);

    private sealed record ManifestPhrase(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("file")] string? File,
        [property: JsonPropertyName("durationMs")] int DurationMs,
        [property: JsonPropertyName("hash")] string? Hash);
}
