using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PitChief.Core.Radio;
using PitChief.Tests.Fakes;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>Generating one voice pack phrase by phrase, on a fake engine, in a temp folder.</summary>
public sealed class VoiceGenJobTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-genjob-" + Guid.NewGuid().ToString("N"));
    private readonly FakeVoiceEngine _engine = new();
    private readonly LogSink<VoiceGenJob> _log = new();
    private readonly List<VoiceGenProgress> _progress = [];
    private readonly string _list;
    private readonly string _pack;

    public VoiceGenJobTests()
    {
        Directory.CreateDirectory(_root);
        _pack = Path.Combine(_root, "voice", "pl");
        _list = Path.Combine(_root, "phrases.pl.txt");
        // Two catalogue lines that are not rules, then rule phrases (with a second variant of "lewa"), then a number.
        File.WriteAllLines(_list,
        [
            "acknowledge/OK\tokej",
            "acknowledge/understood\tzrozumiałem",
            $"{PhraseIds.SpotLeft}\tlewa",
            $"{PhraseIds.SpotLeft}\tz lewej",
            $"{PhraseIds.SpotClear}\tczysto",
            "gap_1_2\tjeden przecinek dwa",
        ]);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static CustomPhrase Own(string id, string text) => new(id, text, CustomPhraseKind.Aside, [], "pl");

    private VoiceGenJob Job(IReadOnlyList<CustomPhrase>? extra = null)
        => new(_engine, Path.Combine(_root, "sample.wav"), _list, _pack, "ja-1a2b", "pl", TimeProvider.System, _log, extra);

    private Task RunAsync(CancellationToken ct = default, Func<CancellationToken, Task>? wait = null, IReadOnlyList<CustomPhrase>? extra = null)
        => Job(extra).RunAsync(wait ?? (_ => Task.CompletedTask), new SyncProgress(_progress), ct);

    private JsonArray Manifest() => JsonNode.Parse(File.ReadAllText(Path.Combine(_pack, PhrasePack.ManifestFile)))!["phrases"]!.AsArray();

    private sealed class SyncProgress(List<VoiceGenProgress> list) : IProgress<VoiceGenProgress>
    {
        public void Report(VoiceGenProgress value) => list.Add(value);
    }

    [Fact]
    public void Rule_phrases_come_first()
    {
        Assert.Equal(["lewa", "z lewej", "czysto", "jeden przecinek dwa", "okej", "zrozumiałem"], Job().Order().Select(o => o.Text));
        Assert.Equal([1, 2], Job().Order().Where(o => o.Id == PhraseIds.SpotLeft).Select(o => o.Variant));
    }

    [Fact]
    public async Task Every_recording_is_trimmed_and_listed_in_the_manifest()
    {
        await RunAsync();

        var manifest = Manifest();
        Assert.Equal(6, manifest.Count);
        var lewa = manifest.Single(p => (string?)p!["text"] == "lewa")!;
        Assert.Equal(PhrasePack.FileName(PhraseIds.SpotLeft, 1), (string?)lewa["file"]);
        var bytes = File.ReadAllBytes(Path.Combine(_pack, (string)lewa["file"]!));
        var seconds = (bytes.Length - 44) / 2.0 / FakeVoiceEngine.Rate;
        Assert.InRange(seconds, 0.2 - 0.02, 0.2 + 0.1); // 4 letters × 0.05 s + margins; the made-up tail is cut
        Assert.Empty(Directory.GetFiles(_pack, "*.raw.wav"));
        Assert.Equal(["sample.wav"], _engine.Samples.Select(Path.GetFileName));
        var pack = PhrasePack.Load(_pack, new LogSink<PhrasePack>());
        Assert.Equal("pl", pack.Language);
        Assert.Equal(24000, pack.SampleRate);
    }

    [Fact]
    public async Task A_resumed_job_skips_what_is_done()
    {
        await RunAsync();
        _engine.Said.Clear();

        await RunAsync();

        Assert.Empty(_engine.Said);
        Assert.Equal(6, Manifest().Count);
    }

    [Fact]
    public async Task A_crash_between_manifest_writes_loses_nothing_but_the_last_files()
    {
        // Review Focus 2: files of the last phrases exist but the manifest (written every 10) does not list them yet.
        await RunAsync();
        var manifest = Manifest();
        var lost = manifest.Skip(4).Select(p => (string)p!["text"]!).ToList();
        var trimmed = new JsonArray([.. manifest.Take(4).Select(p => p!.DeepClone())]);
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(_pack, PhrasePack.ManifestFile)))!;
        root["phrases"] = trimmed;
        File.WriteAllText(Path.Combine(_pack, PhrasePack.ManifestFile), root.ToJsonString());
        _engine.Said.Clear();

        await RunAsync();

        Assert.Equal(lost, _engine.Said);
        Assert.Equal(6, Manifest().Count);
        Assert.Empty(Directory.GetFiles(_pack, "*.tmp"));
    }

    [Fact]
    public async Task Progress_reports_rules_ready_after_the_rule_phrases()
    {
        await RunAsync();

        Assert.Equal(6, _progress[^1].Total);
        Assert.Equal(6, _progress[^1].Done);
        // RequiredIds() is far more than this small list: the rules are ready once every listed rule phrase is done.
        Assert.Contains(_progress, p => p.Done == 4 && p.RulesReady);
        Assert.DoesNotContain(_progress, p => p.Done < 4 && p.RulesReady);
    }

    [Fact]
    public async Task A_failed_phrase_is_skipped_and_twenty_in_a_row_stop_the_job()
    {
        _engine.Refuse.Add("czysto");
        await RunAsync();
        Assert.Equal(5, Manifest().Count);

        File.WriteAllLines(_list, Enumerable.Range(0, 25).Select(i => $"acknowledge/x{i}\tbad {i}"));
        foreach (var i in Enumerable.Range(0, 25)) _engine.Refuse.Add($"bad {i}");
        await Assert.ThrowsAsync<VoiceGenStoppedException>(() => RunAsync());
        Assert.Equal(VoiceGenJob.MaxFailuresInARow, _engine.Said.Count(s => s.StartsWith("bad", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task An_ok_without_a_recording_is_a_failed_phrase_not_a_failed_job()
    {
        _engine.NoFile.Add("czysto");

        await RunAsync();

        Assert.Equal(5, Manifest().Count);
        Assert.DoesNotContain(Manifest(), p => (string?)p!["text"] == "czysto");
        Assert.Empty(Directory.GetFiles(_pack, "*.raw.wav"));
    }

    [Fact]
    public async Task Cancelling_writes_the_manifest()
    {
        using var cts = new CancellationTokenSource();
        _engine.BeforeSay = n =>
        {
            if (n == 3) cts.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(cts.Token));

        Assert.Equal(3, Manifest().Count);
    }

    [Fact]
    public async Task The_job_waits_while_paused_before_each_phrase()
    {
        var waits = 0;
        await RunAsync(wait: _ =>
        {
            waits++;
            return Task.CompletedTask;
        });

        Assert.Equal(6, waits);
    }

    [Fact]
    public void Own_phrases_come_right_after_the_rule_phrases()
    {
        var order = Job([Own("custom/1", "Pyszności!"), Own("custom/2", "A teraz rozmaryn.")]).Order();

        Assert.Equal(["lewa", "z lewej", "czysto", "jeden przecinek dwa", "Pyszności!", "A teraz rozmaryn.", "okej", "zrozumiałem"], order.Select(o => o.Text));
        Assert.Equal(("custom/1", 1), (order[4].Id, order[4].Variant));
    }

    [Fact]
    public async Task An_edited_phrase_is_generated_again_and_an_unchanged_one_is_not()
    {
        await RunAsync(extra: [Own("custom/1", "Pyszności!"), Own("custom/2", "Rozmaryn.")]);
        Assert.Equal(8, Manifest().Count);
        _engine.Said.Clear();

        await RunAsync(extra: [Own("custom/1", "Wyśmienicie!"), Own("custom/2", "Rozmaryn.")]);

        Assert.Equal(["Wyśmienicie!"], _engine.Said);
        Assert.Equal("Wyśmienicie!", (string?)Manifest().Single(p => (string?)p!["id"] == "custom/1")!["text"]);
    }

    [Fact]
    public async Task An_own_phrase_is_said_with_its_speed_and_expression_and_the_rest_with_the_defaults()
    {
        await RunAsync(extra: [Own("custom/1", "Pyszności!") with { Speed = 1.2, Expression = 0.9 }]);

        Assert.Contains(("Pyszności!", 1.2, 0.9), _engine.Deliveries);
        Assert.Contains(("lewa", CustomPhrase.DefaultSpeed, CustomPhrase.DefaultExpression), _engine.Deliveries);
    }

    [Fact]
    public async Task A_changed_speed_or_expression_generates_the_phrase_again()
    {
        await RunAsync(extra: [Own("custom/1", "Pyszności!")]);
        _engine.Said.Clear();

        await RunAsync(extra: [Own("custom/1", "Pyszności!") with { Speed = 0.8 }]);
        await RunAsync(extra: [Own("custom/1", "Pyszności!") with { Speed = 0.8, Expression = 1.0 }]);

        Assert.Equal(["Pyszności!", "Pyszności!"], _engine.Said);
    }

    [Fact]
    public async Task The_default_delivery_keeps_the_hash_of_packs_made_before_it()
    {
        // Otherwise every pack made so far would be generated again.
        await RunAsync(extra: [Own("custom/1", "Pyszności!")]);

        var old = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Pyszności!\nja-1a2b\n0.5/0.3")));
        Assert.Equal(old, (string?)Manifest().Single(p => (string?)p!["id"] == "custom/1")!["hash"]);
    }

    [Fact]
    public async Task An_own_phrase_of_several_words_keeps_its_pauses_and_a_one_word_one_does_not()
    {
        // The fake says: speech, a 0.5 s pause, 0.3 s more. In "Fiu fiu, jazda" the second part is the phrase's own.
        await RunAsync(extra: [Own("custom/1", "Fiu fiu, jazda"), Own("custom/2", "Jazda")]);

        int Ms(string id) => (int)Manifest().First(p => (string?)p!["id"] == id)!["durationMs"]!;
        Assert.True(Ms("custom/1") >= (0.05 * "Fiu fiu, jazda".Length + 0.5 + 0.3) * 1000 - 20, $"{Ms("custom/1")} ms");
        Assert.True(Ms("custom/2") < (0.05 * "Jazda".Length + 0.2) * 1000, $"{Ms("custom/2")} ms");
        Assert.True(Ms(PhraseIds.SpotLeft) < (0.05 * "lewa".Length + 0.2) * 1000, $"{Ms(PhraseIds.SpotLeft)} ms");
    }
}
