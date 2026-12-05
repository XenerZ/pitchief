using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace PitChief.Voice;

/// <summary>How far a pack is: recordings done of all, whether every phrase the rules say is there, time left.</summary>
public sealed record VoiceGenProgress(int Done, int Total, bool RulesReady, TimeSpan? Remaining);

/// <summary>The job gave up: <see cref="VoiceGenJob.MaxFailuresInARow"/> phrases in a row were refused.</summary>
public sealed class VoiceGenStoppedException(string message) : Exception(message);

/// <summary>
/// Generates one voice pack (one voice, one language) phrase by phrase: the rules' phrases first, then the rest of
/// the catalogue, with the voice's own phrases (S4a3) between the two. Every recording is trimmed (<see cref="SpeechTrim"/>) and listed in the pack's manifest, which is
/// written atomically every <see cref="ManifestEvery"/> recordings and at the end; a resumed job skips recordings whose
/// hash (text, voice, settings, an own phrase's speed and expression) is in the manifest with their file.
/// </summary>
public sealed class VoiceGenJob(
    IVoiceEngine engine,
    string sampleFile,
    string phraseListFile,
    string packFolder,
    string voiceId,
    string language,
    TimeProvider time,
    ILogger logger,
    IReadOnlyList<CustomPhrase>? extra = null)
{
    private readonly Dictionary<string, CustomPhrase> _own = (extra ?? []).ToDictionary(p => p.Id, StringComparer.Ordinal);

    public const int ManifestEvery = 10;
    public const int MaxFailuresInARow = 20;
    public const int SampleRate = 24000;
    private static readonly string Settings = $"{ChatterboxEngine.Temperature:0.0}/{ChatterboxEngine.Cfg:0.0}".Replace(',', '.');

    /// <summary>
    /// The phrases in generation order: every variant of the rules' ids first, then the voice's own phrases (variant 1
    /// each), then the rest of the list, list order kept.
    /// </summary>
    public IReadOnlyList<(string Id, int Variant, string Text)> Order()
    {
        var variants = new Dictionary<string, int>(StringComparer.Ordinal);
        var all = new List<(string Id, int Variant, string Text)>();
        foreach (var (id, text) in PhraseList.Read(phraseListFile))
        {
            var variant = variants[id] = variants.GetValueOrDefault(id) + 1;
            all.Add((id, variant, text));
        }

        var rules = PhraseCatalog.RequiredIds().ToHashSet(StringComparer.Ordinal);
        var own = (extra ?? []).Select(p => (p.Id, 1, p.Text));
        return [.. all.Where(p => rules.Contains(p.Id)), .. own, .. all.Where(p => !rules.Contains(p.Id))];
    }

    public async Task RunAsync(Func<CancellationToken, Task> waitWhilePaused, IProgress<VoiceGenProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(waitWhilePaused);
        ArgumentNullException.ThrowIfNull(progress);
        Directory.CreateDirectory(packFolder);
        var partial = Path.Combine(packFolder, PhrasePack.PartialFile);
        File.WriteAllBytes(partial, []);
        var order = Order();
        var rules = PhraseCatalog.RequiredIds().ToHashSet(StringComparer.Ordinal);
        var rulesTotal = order.Count(p => rules.Contains(p.Id));
        var done = ReadManifest();
        var rulesDone = order.Count(p => rules.Contains(p.Id) && IsDone(done, p));
        var finished = order.Count(p => IsDone(done, p));
        var recent = new Queue<TimeSpan>();
        progress.Report(new VoiceGenProgress(finished, order.Count, rulesDone == rulesTotal, null));

        await engine.LoadVoiceAsync(sampleFile, ct).ConfigureAwait(false);
        var unsaved = 0;
        var failures = 0;
        try
        {
            foreach (var phrase in order)
            {
                if (IsDone(done, phrase)) continue;
                await waitWhilePaused(ct).ConfigureAwait(false);
                var started = time.GetTimestamp();
                var file = PhrasePack.FileName(phrase.Id, phrase.Variant);
                var raw = Path.Combine(packFolder, Path.GetFileNameWithoutExtension(file) + ".raw.wav");
                var own = _own.GetValueOrDefault(phrase.Id);
                var result = await engine.SayAsync(phrase.Text, language, raw, own?.Speed ?? CustomPhrase.DefaultSpeed,
                    own?.Expression ?? CustomPhrase.DefaultExpression, ct).ConfigureAwait(false);
                if (result.Ok && !File.Exists(raw)) result = new SayResult(false, 0, "the engine wrote no recording");
                if (!result.Ok)
                {
                    // A CUDA assert breaks the engine process for good: every later phrase would fail too.
                    if (result.Error?.Contains("CUDA error", StringComparison.Ordinal) == true) throw new VoiceEngineFailedException(result.Error);
                    logger.LogWarning("Voice {Voice}: phrase {Id} skipped: {Error}", voiceId, phrase.Id, result.Error);
                    if (++failures >= MaxFailuresInARow)
                        throw new VoiceGenStoppedException($"{MaxFailuresInARow} phrases in a row failed; last: {result.Error}");
                    continue;
                }

                failures = 0;
                var several = own is not null && phrase.Text.Trim().Contains(' ', StringComparison.Ordinal);
                var trimmed = SpeechTrim.KeepFirstUtterance(File.ReadAllBytes(raw), several ? SpeechTrim.PhrasePauseSeconds : SpeechTrim.PauseSeconds);
                File.WriteAllBytes(Path.Combine(packFolder, file), trimmed);
                File.Delete(raw);
                done[file] = new Entry(phrase.Id, phrase.Text, file, (int)((trimmed.Length - 44) * 1000L / (SampleRate * 2)), Hash(phrase));
                finished++;
                if (rules.Contains(phrase.Id)) rulesDone++;

                recent.Enqueue(time.GetElapsedTime(started));
                if (recent.Count > 20) recent.Dequeue();
                var each = TimeSpan.FromTicks((long)recent.Average(t => t.Ticks));
                progress.Report(new VoiceGenProgress(finished, order.Count, rulesDone == rulesTotal, each * (order.Count - finished)));
                if (++unsaved >= ManifestEvery)
                {
                    WriteManifest(order, done);
                    unsaved = 0;
                }
            }
        }
        finally
        {
            WriteManifest(order, done);
        }

        File.Delete(partial);
    }

    private bool IsDone(Dictionary<string, Entry> done, (string Id, int Variant, string Text) phrase)
    {
        var file = PhrasePack.FileName(phrase.Id, phrase.Variant);
        return done.TryGetValue(file, out var entry) && entry.Hash == Hash(phrase) && File.Exists(Path.Combine(packFolder, file));
    }

    // The default delivery adds nothing, so packs made before speed and expression existed keep their recordings.
    private string Hash((string Id, int Variant, string Text) phrase)
    {
        var key = phrase.Text + "\n" + voiceId + "\n" + Settings;
        if (_own.TryGetValue(phrase.Id, out var own) && (own.Speed != CustomPhrase.DefaultSpeed || own.Expression != CustomPhrase.DefaultExpression))
            key += FormattableString.Invariant($"\n{own.Speed:0.###}/{own.Expression:0.###}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    private string ManifestPath => Path.Combine(packFolder, PhrasePack.ManifestFile);

    private Dictionary<string, Entry> ReadManifest()
    {
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        if (!File.Exists(ManifestPath)) return entries;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(ManifestPath))?["phrases"] is not JsonArray phrases) return entries;
            foreach (var p in phrases)
            {
                if ((string?)p?["file"] is { } file && (string?)p["id"] is { } id)
                    entries[file] = new Entry(id, (string?)p["text"] ?? "", file, (int?)p["durationMs"] ?? 0, (string?)p["hash"] ?? "");
            }
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            logger.LogWarning("Voice {Voice}: unreadable manifest, generating again: {Reason}", voiceId, e.Message);
        }

        return entries;
    }

    // In the generation order; through a temporary file, so a crash never leaves a broken manifest.
    private void WriteManifest(IReadOnlyList<(string Id, int Variant, string Text)> order, Dictionary<string, Entry> done)
    {
        var phrases = new JsonArray();
        foreach (var phrase in order)
        {
            if (!done.TryGetValue(PhrasePack.FileName(phrase.Id, phrase.Variant), out var e)) continue;
            phrases.Add(new JsonObject { ["id"] = e.Id, ["text"] = e.Text, ["file"] = e.File, ["durationMs"] = e.DurationMs, ["hash"] = e.Hash });
        }

        var manifest = new JsonObject
        {
            ["version"] = 1,
            ["language"] = language,
            ["voice"] = voiceId,
            ["sampleRate"] = SampleRate,
            ["phrases"] = phrases,
        };
        var temp = ManifestPath + ".tmp";
        File.WriteAllText(temp, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, ManifestPath, overwrite: true);
    }

    private sealed record Entry(string Id, string Text, string File, int DurationMs, string Hash);
}
