using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Core.Radio;
using PitChief.Tests.Fakes;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>The generation service: queue, session pause, resume after a restart — fake engine, temp folders.</summary>
public sealed class VoiceGenServiceTests : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-genservice-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 11, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeVoiceEngine _engine = new();
    private readonly FakeRaceStateStream _race = new();
    private readonly AppSettingsStore _settings;
    private readonly VoiceLibrary _voices;
    private readonly RadioService _radio;
    private readonly string _phrases;
    private readonly string _engineFolder;
    private readonly List<VoiceGenService> _services = [];
    private long _free = 50L << 30;
    private int _radioChanges;

    public VoiceGenServiceTests()
    {
        Directory.CreateDirectory(_root);
        _settings = new AppSettingsStore(Path.Combine(_root, "settings.json"));
        _settings.Save(_settings.Load() with { VoiceLanguage = "pl" });
        _voices = new VoiceLibrary(Path.Combine(_root, "voices"), Path.Combine(_root, "app-voice"), _time);
        _radio = new RadioService(new FakeRaceStateStream(), new FakeFieldService(), _settings, new FakeAudioOutput(), _time, new LogSink<RadioService>(), _voices);
        _radio.Reload();
        _radio.Changed += () => Interlocked.Increment(ref _radioChanges);
        _phrases = Path.Combine(_root, "app-voice");
        Directory.CreateDirectory(_phrases);
        File.WriteAllLines(Path.Combine(_phrases, "phrases.pl.txt"),
        [
            $"{PhraseIds.SpotLeft}\tlewa",
            $"{PhraseIds.SpotRight}\tprawa",
            $"{PhraseIds.SpotClear}\tczysto",
            "acknowledge/OK\tokej",
            "acknowledge/understood\tzrozumiałem",
            "gap_1_2\tjeden przecinek dwa",
        ]);
        _engineFolder = Path.Combine(_root, "voicegen");
        EngineReady(true);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var service in _services) await service.DisposeAsync();
        await _radio.DisposeAsync();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void EngineReady(bool ready)
    {
        Directory.CreateDirectory(_engineFolder);
        var installed = Path.Combine(_engineFolder, "installed.json");
        if (ready) File.WriteAllText(installed, "{}");
        else File.Delete(installed);
    }

    private VoiceGenService Service()
    {
        var installer = new VoiceEngineInstaller(_engineFolder, _root, null!, null!, _ => _free, _ => Task.FromResult(new EngineHello("cuda", 10)), new LogSink<VoiceEngineInstaller>());
        var service = new VoiceGenService(_voices, () => _engine, installer, _race, _radio, _settings, _phrases, _ => _free, _time, new LogSink<VoiceGenService>())
        {
            Delay = (_, ct) => Task.Delay(5, ct),
        };
        _services.Add(service);
        return service;
    }

    private VoiceInfo Voice()
    {
        var sample = Path.Combine(_root, "sample.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        return _voices.Add("Ja", sample, consent: true);
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The condition never came true.");
            await Task.Delay(10);
        }
    }

    private static RaceState Session(bool inSession) => RaceState.Empty with { InSession = inSession };

    [Fact]
    public async Task An_imported_voice_without_a_sample_is_never_queued()
    {
        var voice = Voice();
        Directory.CreateDirectory(_voices.PackFolder(voice.Id, "pl"));
        File.WriteAllText(Path.Combine(_voices.PackFolder(voice.Id, "pl"), "phrases.json"), """{ "version": 1, "phrases": [] }""");
        var file = Path.Combine(_root, "ja.pcvoice");
        _voices.ExportPackage(voice.Id, ["pl"], file);
        var imported = _voices.ImportPackage(file);
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(imported.Id, "en");

        Assert.Equal("idle", service.StateOf(imported.Id, "en").Status);
        Assert.Empty(_engine.Said);
    }

    [Fact]
    public async Task A_queued_voice_is_generated_and_reported_done()
    {
        var voice = Voice();
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "done");

        Assert.Equal(6, _engine.Said.Count);
        Assert.True(_voices.HasPack(voice.Id, "pl"));
        Assert.Equal(6, service.StateOf(voice.Id, "pl").Progress?.Done);
    }

    [Fact]
    public async Task The_job_waits_during_a_session_and_resumes_ten_seconds_after_it()
    {
        var voice = Voice();
        _race.Publish(Session(true));
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "waiting-session");
        _race.Publish(Session(false));
        _time.Advance(TimeSpan.FromSeconds(9));
        await Task.Delay(200);
        Assert.Empty(_engine.Said);

        _time.Advance(TimeSpan.FromSeconds(2));
        await Until(() => service.StateOf(voice.Id, "pl").Status == "done");
    }

    [Fact]
    public async Task A_session_flicker_does_not_resume_before_ten_seconds()
    {
        var voice = Voice();
        _race.Publish(Session(true));
        var service = Service();
        await service.StartAsync(CancellationToken.None);
        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "waiting-session");

        _race.Publish(Session(false));
        _time.Advance(TimeSpan.FromSeconds(6));
        _race.Publish(Session(true));
        _race.Publish(Session(false));
        _time.Advance(TimeSpan.FromSeconds(6));
        await Task.Delay(200);

        Assert.Empty(_engine.Said);
        Assert.Equal("waiting-session", service.StateOf(voice.Id, "pl").Status);
        _time.Advance(TimeSpan.FromSeconds(5));
        await Until(() => service.StateOf(voice.Id, "pl").Status == "done");
    }

    [Fact]
    public async Task An_unfinished_queue_resumes_after_a_restart()
    {
        var voice = Voice();
        EngineReady(false);
        var first = Service();
        await first.StartAsync(CancellationToken.None);
        first.Enqueue(voice.Id, "pl");
        await first.DisposeAsync();
        Assert.Empty(_engine.Said);

        EngineReady(true);
        var second = Service();
        await second.StartAsync(CancellationToken.None);

        await Until(() => second.StateOf(voice.Id, "pl").Status == "done");
        Assert.Equal(6, _engine.Said.Count);
    }

    [Fact]
    public async Task Deleting_a_voice_that_is_generating_stops_it_first()
    {
        var voice = Voice();
        _settings.Save(_settings.Load() with { ActiveVoice = voice.Id });
        var service = Service();
        Task? deleting = null;
        _engine.BeforeSay = n =>
        {
            if (n == 2) deleting = service.DeleteVoiceAsync(voice.Id);
        };
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => deleting is not null);
        await deleting!;

        Assert.Equal(2, _engine.Said.Count);
        Assert.False(Directory.Exists(_voices.VoiceFolder(voice.Id)));
        Assert.Null(_voices.Find(voice.Id));
        Assert.Null(_settings.Load().ActiveVoice);
        Assert.Equal("idle", service.StateOf(voice.Id, "pl").Status);
        Assert.DoesNotContain(voice.Id, File.ReadAllText(Path.Combine(_voices.VoicesFolder, "queue.json")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_a_language_stops_it_and_removes_what_it_made()
    {
        var voice = Voice();
        var service = Service();
        Task? cancelling = null;
        _engine.BeforeSay = n =>
        {
            if (n == 2) cancelling = service.CancelAsync(voice.Id, "pl");
        };
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => cancelling is not null);
        await cancelling!;

        Assert.Equal(2, _engine.Said.Count);
        Assert.False(Directory.Exists(_voices.PackFolder(voice.Id, "pl")));
        Assert.NotNull(_voices.Find(voice.Id));
        Assert.Equal("idle", service.StateOf(voice.Id, "pl").Status);
        Assert.DoesNotContain(voice.Id, File.ReadAllText(Path.Combine(_voices.VoicesFolder, "queue.json")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_a_queued_language_leaves_the_other_one_queued()
    {
        var voice = Voice();
        EngineReady(false);
        var service = Service();
        await service.StartAsync(CancellationToken.None);
        service.Enqueue(voice.Id, "pl");
        service.Enqueue(voice.Id, "en");

        await service.CancelAsync(voice.Id, "en");

        Assert.Equal("queued", service.StateOf(voice.Id, "pl").Status);
        Assert.Equal("idle", service.StateOf(voice.Id, "en").Status);
        Assert.Empty(_engine.Said);
    }

    [Fact]
    public async Task The_radio_is_told_about_new_recordings_at_most_every_thirty_seconds()
    {
        var voice = Voice();
        _settings.Save(_settings.Load() with { ActiveVoice = voice.Id });
        _radio.Reload();
        _radioChanges = 0;
        _engine.BeforeSay = _ => _time.Advance(TimeSpan.FromSeconds(10));
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "done");

        // Six phrases 10 s apart: at 30 s, at 60 s, and once more at the end.
        Assert.Equal(3, _radioChanges);
        Assert.Equal("Ja", _radio.ActiveVoiceName);
    }

    [Fact]
    public async Task Without_a_ready_engine_jobs_wait()
    {
        var voice = Voice();
        EngineReady(false);
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Error == "waiting-engine");
        await Task.Delay(100);

        Assert.Equal("queued", service.StateOf(voice.Id, "pl").Status);
        Assert.Empty(_engine.Said);
    }

    [Fact]
    public async Task Manual_pause_survives_a_restart()
    {
        var voice = Voice();
        EngineReady(false);
        var first = Service();
        await first.StartAsync(CancellationToken.None);
        first.Enqueue(voice.Id, "pl");
        first.Pause(voice.Id);
        await first.DisposeAsync();

        EngineReady(true);
        var second = Service();
        await second.StartAsync(CancellationToken.None);
        await Task.Delay(200);

        Assert.Equal("paused", second.StateOf(voice.Id, "pl").Status);
        Assert.Empty(_engine.Said);
        second.Resume(voice.Id);
        await Until(() => second.StateOf(voice.Id, "pl").Status == "done");
    }

    [Fact]
    public async Task A_pause_while_a_phrase_finishes_stays_paused()
    {
        // Audit 1: the finished phrase's progress used to overwrite "paused" with "generating" for good.
        var voice = Voice();
        var service = Service();
        _engine.AfterSay = n =>
        {
            if (n == 2) service.Pause(voice.Id);
        };
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => _engine.Said.Count >= 2);
        await Task.Delay(200);

        Assert.Equal("paused", service.StateOf(voice.Id, "pl").Status);
        Assert.Equal(2, _engine.Said.Count);
    }

    [Fact]
    public async Task A_sample_the_engine_rejects_is_not_added()
    {
        var sample = Path.Combine(_root, "short.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        _engine.SampleError = "too short";
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        var error = await Assert.ThrowsAsync<VoiceSampleException>(() => service.AddVoiceAsync("Krótki", sample, true, "pl", CancellationToken.None));

        Assert.Equal("too short", error.Message);
        Assert.Single(_voices.List());
    }

    [Fact]
    public async Task A_voice_whose_sample_is_being_checked_is_not_queued_from_the_list()
    {
        var sample = Path.Combine(_root, "long.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        var check = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _engine.BeforeLoad = () => check.Task;
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        var adding = service.AddVoiceAsync("Ja", sample, true, "pl", CancellationToken.None);
        await Until(() => _voices.List().Count == 2);
        var id = _voices.List()[1].Id;
        Assert.Equal("checking", service.StateOf(id, "pl").Status);
        service.Enqueue(id, "pl");
        service.Enqueue(id, "en");
        await Task.Delay(100);
        Assert.Empty(_engine.Said);
        Assert.Equal("checking", service.StateOf(id, "pl").Status);

        check.SetResult();
        await adding;

        await Until(() => service.StateOf(id, "pl").Status == "done");
        Assert.Equal("idle", service.StateOf(id, "en").Status);
        // The sample check, then the job itself (it loads the voice it generates).
        Assert.Equal(2, _engine.Samples.Count(s => s.Contains(id, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_refused_sample_is_reported_even_when_its_copy_cannot_be_deleted()
    {
        var sample = Path.Combine(_root, "locked.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        File.SetAttributes(sample, FileAttributes.ReadOnly);   // the copy is read-only too: deleting its folder fails
        _engine.SampleError = "too short";
        var service = Service();
        await service.StartAsync(CancellationToken.None);
        try
        {
            var error = await Assert.ThrowsAsync<VoiceSampleException>(() => service.AddVoiceAsync("Ja", sample, true, "pl", CancellationToken.None));

            Assert.Equal("too short", error.Message);
        }
        finally
        {
            foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task A_pack_whose_engine_crashed_is_not_done_after_a_restart()
    {
        // Robercik: the engine died mid-pack, the failed job left the queue and the partial phrases.json read as done.
        var voice = Voice();
        _engine.BeforeSay = said => { if (said == 3) throw new VoiceEngineFailedException("the engine stopped"); };
        var first = Service();
        await first.StartAsync(CancellationToken.None);
        first.Enqueue(voice.Id, "pl");
        await Until(() => first.StateOf(voice.Id, "pl").Status == "failed");
        await first.DisposeAsync();

        var second = Service();
        await second.StartAsync(CancellationToken.None);

        Assert.Equal("idle", second.StateOf(voice.Id, "pl").Status);
        Assert.False(_voices.HasPack(voice.Id, "pl"));
    }

    private const string CudaError = "RuntimeError: CUDA error: device-side assert triggered";

    [Fact]
    public async Task A_cuda_error_restarts_the_engine_and_the_pack_goes_on()
    {
        // Robercik: one CUDA assert broke the engine process and every phrase after it failed (20 in a row).
        var voice = Voice();
        var failed = false;
        _engine.ErrorAt = said => said == 3 && !failed && (failed = true) ? CudaError : null;
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status is "done" or "failed");

        Assert.Equal("done", service.StateOf(voice.Id, "pl").Status);
        Assert.Equal(2, _engine.Starts);
        Assert.Equal(6, Directory.GetFiles(_voices.PackFolder(voice.Id, "pl"), "*.wav").Length);
    }

    [Fact]
    public async Task An_engine_that_keeps_breaking_without_a_recording_fails_the_job()
    {
        var voice = Voice();
        _engine.ErrorAt = _ => CudaError;
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "failed");

        Assert.Equal(1 + VoiceGenService.MaxEngineRestarts, _engine.Starts);
        Assert.Contains("CUDA", service.StateOf(voice.Id, "pl").Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_little_disk_space_fails_the_job_before_it_starts()
    {
        var voice = Voice();
        _free = 400L << 20;
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "failed");

        Assert.Contains("disk", service.StateOf(voice.Id, "pl").Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_engine.Said);
    }

    private static CustomPhrase Aside(string text, string language = "pl") => new("", text, CustomPhraseKind.Aside, [], language);

    [Fact]
    public async Task Saving_phrases_queues_the_voice_even_when_its_pack_is_done()
    {
        var voice = Voice();
        var service = Service();
        await service.StartAsync(CancellationToken.None);
        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "done");
        _engine.Said.Clear();

        await service.SavePhrasesAsync(voice.Id, Chattiness.Often, [Aside("Pyszności!")]);

        await Until(() => service.StateOf(voice.Id, "pl").Status == "done" && _engine.Said.Count > 0);
        Assert.Equal(["Pyszności!"], _engine.Said);
        Assert.Equal(Chattiness.Often, _voices.Find(voice.Id)!.Chattiness);
    }

    [Fact]
    public async Task Saving_phrases_while_the_voice_generates_restarts_the_job_with_them()
    {
        var voice = Voice();
        var service = Service();
        Task? saving = null;
        _engine.BeforeSay = n =>
        {
            // Once: the cancelled phrase is not counted, so the restarted job sees n == 1 again.
            if (n == 1 && saving is null) saving = service.SavePhrasesAsync(voice.Id, Chattiness.Sometimes, [Aside("Pyszności!")]);
        };
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => saving is not null);
        await saving!;
        await Until(() => service.StateOf(voice.Id, "pl").Status == "done");

        Assert.Contains("Pyszności!", _engine.Said);
        Assert.True(File.Exists(Path.Combine(_voices.PackFolder(voice.Id, "pl"), "custom__1__1.wav")));
    }

    [Fact]
    public async Task Editing_the_phrase_being_generated_ends_with_its_new_text()
    {
        // Audit 4: the save deleted the recording the engine had just written and the job failed on it, or wrote
        // the old text back into the manifest.
        var voice = _voices.SavePhrases(Voice().Id, Chattiness.Sometimes, [Aside("stare")]);
        var service = Service();
        Task? saving = null;
        _engine.AfterSay = _ =>
        {
            if (_engine.Said[^1] == "stare" && saving is null)
                saving = service.SavePhrasesAsync(voice.Id, Chattiness.Sometimes, [voice.CustomPhrases[0] with { Text = "nowe" }]);
        };
        var states = new List<string>();
        service.Changed += () =>
        {
            lock (states) states.Add(service.StateOf(voice.Id, "pl").Status);
        };
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => saving is not null);
        await saving!;
        await Until(() => service.StateOf(voice.Id, "pl").Status is "done" or "failed");

        Assert.Equal("done", service.StateOf(voice.Id, "pl").Status);
        lock (states) Assert.DoesNotContain("failed", states);
        var manifest = File.ReadAllText(Path.Combine(_voices.PackFolder(voice.Id, "pl"), PhrasePack.ManifestFile));
        Assert.Contains("\"nowe\"", manifest, StringComparison.Ordinal);
        Assert.DoesNotContain("\"stare\"", manifest, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_the_phrases_of_the_jobs_language_are_generated()
    {
        var voice = Voice();
        _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("Pyszności!"), Aside("Delicious!", "en")]);
        var service = Service();
        await service.StartAsync(CancellationToken.None);

        service.Enqueue(voice.Id, "pl");
        await Until(() => service.StateOf(voice.Id, "pl").Status == "done");

        Assert.Contains("Pyszności!", _engine.Said);
        Assert.DoesNotContain("Delicious!", _engine.Said);
    }
}
