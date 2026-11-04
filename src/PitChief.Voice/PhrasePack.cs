using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PitChief.Core.Radio;

namespace PitChief.Voice;

/// <summary>One recorded clip. <paramref name="File"/> is the full path of its WAV file.</summary>
public sealed record PhraseClip(string Id, string Text, string File, int DurationMs);

/// <summary>
/// The recorded voice: <c>phrases.json</c> plus WAV files in one folder (<c>voice/&lt;language&gt;</c>). A call is
/// spoken whole or not at all: if any of its clips is missing, <see cref="Resolve"/> gives null and logs once per id.
/// </summary>
public sealed class PhrasePack
{
    public const string ManifestFile = "phrases.json";

    private readonly IReadOnlyDictionary<string, PhraseClip> _clips;
    private readonly HashSet<string> _missing;
    private readonly ILogger? _logger;
    private readonly ConcurrentDictionary<string, bool> _logged = new();

    private PhrasePack(string language, int sampleRate, IReadOnlyDictionary<string, PhraseClip> clips, HashSet<string> missing, ILogger? logger)
    {
        Language = language;
        SampleRate = sampleRate;
        _clips = clips;
        _missing = missing;
        _logger = logger;
    }

    /// <summary>No voice at all (no folder, or a broken manifest).</summary>
    public static PhrasePack Empty { get; } = new("", 0, new Dictionary<string, PhraseClip>(), [], null);

    public string Language { get; }

    public int SampleRate { get; }

    /// <summary>Every clip in the manifest has its file (an empty pack is not complete).</summary>
    public bool IsComplete => _clips.Count > 0 && _missing.Count == 0;

    /// <summary>Ids in the manifest whose file is missing.</summary>
    public IReadOnlyList<string> Missing => [.. _missing.Order(StringComparer.Ordinal)];

    public static PhrasePack Load(string folder, ILogger logger)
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

        var clips = new Dictionary<string, PhraseClip>(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in phrases.Where(p => !string.IsNullOrEmpty(p.Id) && !string.IsNullOrEmpty(p.File)))
        {
            var file = Path.Combine(folder, p.File!);
            if (File.Exists(file))
                clips[p.Id!] = new PhraseClip(p.Id!, p.Text ?? "", file, p.DurationMs);
            else
                missing.Add(p.Id!);
        }

        return new PhrasePack(manifest.Language ?? "", manifest.SampleRate, clips, missing, logger);
    }

    /// <summary>The clips that say <paramref name="call"/>, in order; null when any is missing (nothing is said).</summary>
    public IReadOnlyList<PhraseClip>? Resolve(RadioCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var result = new List<PhraseClip>();
        foreach (var id in call.Parts.SelectMany(p => NumberGrammar.Clips(p, Language)))
        {
            if (_clips.TryGetValue(id, out var clip))
            {
                result.Add(clip);
                continue;
            }

            if (_logger is not null && _logged.TryAdd(id, true))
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
