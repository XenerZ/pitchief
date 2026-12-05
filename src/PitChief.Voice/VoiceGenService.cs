using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Core;

namespace PitChief.Voice;

/// <summary>
/// Where one voice pack stands. <paramref name="Status"/> is "idle", "checking" (the new voice's sample is being checked), "queued", "generating", "paused",
/// "waiting-session", "failed" or "done"; a queued job without a ready engine has <paramref name="Error"/> "waiting-engine".
/// </summary>
public sealed record VoiceGenState(string Status, VoiceGenProgress? Progress, string? Error);

/// <summary>
/// Generates the user's voice packs in the background (spec S4a2 §4.3), one job at a time, from a queue kept in
/// <c>&lt;voices&gt;\queue.json</c> so that unfinished jobs and manual pauses survive a restart. Nothing is generated
/// while a session runs, nor until <see cref="SessionCoolDown"/> after it. The radio hears about new recordings of the
/// active voice at most every <see cref="RadioEvery"/> and at the end of the job. The engine process is started for
/// the first job and stopped <see cref="EngineIdle"/> after the last one.
/// </summary>
public sealed class VoiceGenService(
    VoiceLibrary voices,
    Func<IVoiceEngine> engineFactory,
    VoiceEngineInstaller installer,
    IRaceStateStream race,
    RadioService radio,
    AppSettingsStore settings,
    string phraseListsFolder,
    Func<string, long> freeBytes,
    TimeProvider time,
    ILogger<VoiceGenService> logger) : IAsyncDisposable, IDisposable
{
    public const string QueueFile = "queue.json";
    public const long MinFreeBytes = 500L << 20;

    /// <summary>Engine restarts in a row (none of them made a recording) before a job fails.</summary>
    public const int MaxEngineRestarts = 3;
    public static readonly TimeSpan SessionCoolDown = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan RadioEvery = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan EngineIdle = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(1);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly Lock _gate = new();
    private readonly List<Job> _queue = [];
    private readonly HashSet<string> _adding = [];   // voices whose sample the engine is still checking
    private readonly Dictionary<(string Voice, string Language), VoiceGenState> _states = [];
    private readonly SemaphoreSlim _wake = new(0);
    private readonly SemaphoreSlim _engineLock = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private DateTimeOffset? _lastSession;
    private Running? _running;
    private SharedEngine? _engine;
    private int _engineUsers;
    private DateTimeOffset _engineUsed;
    private IDisposable? _subscription;
    private Task? _loop;
    private bool _disposed;

    /// <summary>Raised (on any thread) when a job's state changed.</summary>
    public event Action? Changed;

    /// <summary>The wait between session checks; tests replace it.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = (span, ct) => Task.Delay(span, time, ct);

    private string QueuePath => Path.Combine(voices.VoicesFolder, QueueFile);

    public Task StartAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            foreach (var job in ReadQueue())
            {
                if (voices.Find(job.VoiceId) is null || _queue.Any(j => j.Same(job.VoiceId, job.Language))) continue;
                _queue.Add(job);
                _states[job.Key] = new VoiceGenState(job.Paused ? "paused" : "queued", null, null);
            }

            if (race.Current.InSession) _lastSession = time.GetUtcNow();
        }

        _subscription = race.Subscribe(OnState, maxHz: 10);
        installer.Changed += Wake;
        _loop = Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>Adds a voice from the user's sample, lets the engine check the sample, then queues its pack.</summary>
    /// <exception cref="ArgumentException">No consent, no name, or not a WAV/MP3 file (from <see cref="VoiceLibrary.Add"/>).</exception>
    /// <exception cref="VoiceSampleException">The engine refused the sample; the voice is not kept.</exception>
    /// <exception cref="InvalidOperationException">The voice engine is not installed.</exception>
    public async Task<VoiceInfo> AddVoiceAsync(string name, string sampleFile, bool consent, string language, CancellationToken ct)
    {
        if (installer.Status.State != EngineState.Ready) throw new InvalidOperationException("The voice engine is not installed.");
        var voice = voices.Add(name, sampleFile, consent);
        lock (_gate) _adding.Add(voice.Id);
        Raise();
        try
        {
            var engine = await AcquireEngineAsync(ct).ConfigureAwait(false);
            try
            {
                await new VoiceView(engine).LoadVoiceAsync(Path.Combine(voices.VoiceFolder(voice.Id), voice.SampleFile), ct).ConfigureAwait(false);
            }
            finally
            {
                ReleaseEngine();
            }
        }
        catch
        {
            lock (_gate) _adding.Remove(voice.Id);
            try
            {
                voices.Delete(voice.Id);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The sample's error is what the user needs; the folder is left behind and can be deleted from the list.
                logger.LogWarning(e, "Could not remove the refused voice {Voice}", voice.Id);
            }

            Raise();
            throw;
        }

        lock (_gate) _adding.Remove(voice.Id);
        Enqueue(voice.Id, language);
        return voice;
    }

    /// <summary>
    /// Saves a voice's own phrases and chattiness (<see cref="VoiceLibrary.SavePhrases"/>) and generates what changed:
    /// a running job of that voice starts over (finished recordings are skipped by their hash), and every language
    /// that has phrases or a pack is queued again.
    /// </summary>
    /// <exception cref="ArgumentException">A phrase is refused (see <see cref="VoiceLibrary.SavePhrases"/>).</exception>
    public async Task<VoiceInfo> SavePhrasesAsync(string voiceId, Chattiness chattiness, IReadOnlyList<CustomPhrase> phrases)
    {
        var voice = voices.SavePhrases(voiceId, chattiness, phrases);
        Running? running;
        lock (_gate) running = _running?.Job.VoiceId == voiceId ? _running : null;
        if (running is not null) await running.Cancel.CancelAsync().ConfigureAwait(false);   // it stays queued and starts over

        var folder = voices.VoiceFolder(voiceId);
        var languages = voice.CustomPhrases.Select(p => p.Language)
            .Concat(Directory.Exists(folder) ? Directory.EnumerateDirectories(folder).Select(Path.GetFileName).OfType<string>() : [])
            .Distinct(StringComparer.Ordinal);
        foreach (var language in languages) Enqueue(voiceId, language);
        if (settings.Load().ActiveVoice == voiceId) radio.NotifyPackChanged();   // edited phrases lost their old recordings
        Raise();
        return voice;
    }

    /// <summary>Queues the pack of a voice in a language (nothing when it is already queued or paused).</summary>
    public void Enqueue(string voiceId, string language)
    {
        lock (_gate)
        {
            // A voice whose sample is still being checked is queued by AddVoiceAsync itself once it passes.
            if (_adding.Contains(voiceId) || voices.Find(voiceId) is not { CanGenerate: true } || _queue.Any(j => j.Same(voiceId, language))) return;
            var job = new Job(voiceId, language);
            _queue.Add(job);
            _states[job.Key] = new VoiceGenState("queued", null, null);
            SaveQueue();
        }

        Raise();
        Wake();
    }

    /// <summary>Pauses every job of the voice (a running one stops after its current phrase and keeps its recordings).</summary>
    public void Pause(string voiceId)
    {
        Running? running;
        lock (_gate)
        {
            foreach (var job in _queue.Where(j => j.VoiceId == voiceId))
            {
                job.Paused = true;
                _states[job.Key] = new VoiceGenState("paused", _states.GetValueOrDefault(job.Key)?.Progress, null);
            }

            running = _running?.Job.VoiceId == voiceId ? _running : null;
            SaveQueue();
        }

        running?.Cancel.Cancel();
        Raise();
    }

    public void Resume(string voiceId)
    {
        lock (_gate)
        {
            foreach (var job in _queue.Where(j => j.VoiceId == voiceId && j.Paused))
            {
                job.Paused = false;
                _states[job.Key] = new VoiceGenState("queued", _states.GetValueOrDefault(job.Key)?.Progress, null);
            }

            SaveQueue();
        }

        Raise();
        Wake();
    }

    /// <summary>
    /// Cancels one language of a voice: its job leaves the queue, a running one is stopped and waited for, and the
    /// language's pack (what it made so far) is removed, so it never reads as done. The voice and its other languages stay.
    /// </summary>
    public async Task CancelAsync(string voiceId, string language)
    {
        Running? running;
        lock (_gate)
        {
            _queue.RemoveAll(j => j.Same(voiceId, language));
            _states.Remove((voiceId, language));
            running = _running?.Job.Same(voiceId, language) == true ? _running : null;
            SaveQueue();
        }

        if (running is not null)
        {
            await running.Cancel.CancelAsync().ConfigureAwait(false);
            await running.Done.Task.ConfigureAwait(false);
            lock (_gate) _states.Remove((voiceId, language));   // the stopped job may have reported once more
        }

        var pack = voices.PackFolder(voiceId, language);
        if (Directory.Exists(pack)) Directory.Delete(pack, recursive: true);
        if (IsActive(new Job(voiceId, language))) radio.NotifyPackChanged();
        Raise();
    }

    /// <summary>
    /// Deletes a voice: its jobs leave the queue, a running one is stopped and waited for, then its folder goes. When
    /// it was the active voice the radio goes back to the built-in one.
    /// </summary>
    public async Task DeleteVoiceAsync(string voiceId)
    {
        Running? running;
        lock (_gate)
        {
            _queue.RemoveAll(j => j.VoiceId == voiceId);
            foreach (var key in _states.Keys.Where(k => k.Voice == voiceId).ToList()) _states.Remove(key);
            running = _running?.Job.VoiceId == voiceId ? _running : null;
            SaveQueue();
        }

        if (running is not null)
        {
            await running.Cancel.CancelAsync().ConfigureAwait(false);
            await running.Done.Task.ConfigureAwait(false);
        }

        voices.Delete(voiceId);
        if (settings.Load() is { } current && current.ActiveVoice == voiceId)
        {
            settings.Save(current with { ActiveVoice = null });
            radio.Reload();
        }

        Raise();
    }

    public VoiceGenState StateOf(string voiceId, string language)
    {
        lock (_gate)
        {
            if (_adding.Contains(voiceId)) return new VoiceGenState("checking", null, null);
            if (_states.TryGetValue((voiceId, language), out var state)) return state;
        }

        return new VoiceGenState(voices.HasPack(voiceId, language) ? "done" : "idle", null, null);
    }

    private void OnState(RaceState state)
    {
        if (!state.InSession) return;
        lock (_gate) _lastSession = time.GetUtcNow();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                Job? job;
                lock (_gate) job = _queue.FirstOrDefault(j => !j.Paused);
                if (job is null)
                {
                    await ReleaseIdleEngineAsync().ConfigureAwait(false);
                    await _wake.WaitAsync(PollEvery, ct).ConfigureAwait(false);
                    continue;
                }

                if (installer.Status.State != EngineState.Ready)
                {
                    Set(job, new VoiceGenState("queued", null, "waiting-engine"));
                    await _wake.WaitAsync(PollEvery, ct).ConfigureAwait(false);
                    continue;
                }

                await RunJobAsync(job, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down: unfinished jobs stay in queue.json.
        }
    }

    private async Task RunJobAsync(Job job, CancellationToken ct)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var running = new Running(job, cancel);
        lock (_gate) _running = running;
        var acquired = false;
        var drop = false;
        Reporter? progress = null;
        try
        {
            if (voices.Find(job.VoiceId) is not { } voice)
            {
                Finish(job, null);
                return;
            }

            await WaitWhileInSessionAsync(job, cancel.Token).ConfigureAwait(false);
            if (freeBytes(voices.VoicesFolder) < MinFreeBytes)
            {
                Finish(job, new VoiceGenState("failed", null, $"Not enough free disk space ({MinFreeBytes >> 20} MB needed)"));
                return;
            }

            Set(job, new VoiceGenState("generating", null, null));
            var engine = await AcquireEngineAsync(cancel.Token).ConfigureAwait(false);
            acquired = true;
            var generation = new VoiceGenJob(
                new VoiceView(engine),
                Path.Combine(voices.VoiceFolder(voice.Id), voice.SampleFile),
                Path.Combine(phraseListsFolder, $"phrases.{job.Language}.txt"),
                voices.PackFolder(voice.Id, job.Language),
                voice.Id,
                job.Language,
                time,
                logger,
                [.. voice.CustomPhrases.Where(p => p.Language == job.Language)]);
            progress = new Reporter(this, job);
            await generation.RunAsync(c => WaitWhileInSessionAsync(job, c), progress, cancel.Token).ConfigureAwait(false);
            if (IsActive(job)) radio.NotifyPackChanged();
            Finish(job, new VoiceGenState("done", progress.Last, null));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Paused or deleted: Pause and DeleteVoiceAsync have set the state.
        }
        catch (Exception e) when (e is VoiceGenStoppedException or VoiceSampleException or VoiceEngineFailedException
                                      or IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(e, "Voice {Voice} ({Language}) failed", job.VoiceId, job.Language);
            drop = e is VoiceEngineFailedException or Win32Exception;
            if (progress?.Recorded == true) job.Restarts = 0;
            if (e is VoiceEngineFailedException && job.Restarts < MaxEngineRestarts)
            {
                job.Restarts++;   // runs again on a new engine process; finished recordings are skipped
                Set(job, new VoiceGenState("queued", StateOf(job.VoiceId, job.Language).Progress, null));
            }
            else
            {
                Finish(job, new VoiceGenState("failed", StateOf(job.VoiceId, job.Language).Progress, e.Message));
            }
        }
        finally
        {
            if (acquired) ReleaseEngine();
            if (drop) await DropEngineAsync().ConfigureAwait(false);   // after the release: a used engine is never dropped
            lock (_gate) _running = null;
            running.Done.TrySetResult();
        }
    }

    // Blocks during a session and for SessionCoolDown after it (any session state in that time starts it again).
    private async Task WaitWhileInSessionAsync(Job job, CancellationToken ct)
    {
        VoiceGenState? before = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var now = time.GetUtcNow();
            lock (_gate)
            {
                if (race.Current.InSession) _lastSession = now;
                if (_lastSession is not { } last || now - last >= SessionCoolDown) break;
            }

            if (before is null)
            {
                before = StateOf(job.VoiceId, job.Language);
                Set(job, new VoiceGenState("waiting-session", before.Progress, null));
            }

            await Delay(PollEvery, ct).ConfigureAwait(false);
        }

        if (before is not null) Set(job, before with { Status = "generating" });
    }

    private bool IsActive(Job job)
    {
        try
        {
            var current = settings.Load();
            return current.ActiveVoice == job.VoiceId && (current.VoiceLanguage ?? current.Language) == job.Language;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task<SharedEngine> AcquireEngineAsync(CancellationToken ct)
    {
        await _engineLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_engine is null)
            {
                var engine = engineFactory();
                try
                {
                    await engine.StartAsync(ct).ConfigureAwait(false);
                }
                catch
                {
                    await engine.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                _engine = new SharedEngine(engine);
            }

            _engineUsers++;
            _engineUsed = time.GetUtcNow();
            return _engine;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private void ReleaseEngine()
    {
        lock (_gate)
        {
            _engineUsers--;
            _engineUsed = time.GetUtcNow();
        }
    }

    private async Task ReleaseIdleEngineAsync()
    {
        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_engine is null || _engineUsers > 0 || time.GetUtcNow() - _engineUsed < EngineIdle) return;
            await _engine.Engine.DisposeAsync().ConfigureAwait(false);
            _engine = null;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private async Task DropEngineAsync()
    {
        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_engine is null || _engineUsers > 0) return;
            await _engine.Engine.DisposeAsync().ConfigureAwait(false);
            _engine = null;
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private void Set(Job job, VoiceGenState state)
    {
        lock (_gate)
        {
            if (!_queue.Contains(job) || _states.GetValueOrDefault(job.Key) == state) return;
            if (job.Paused && state.Status == "generating") return;   // a phrase that finished after Pause must not undo it
            _states[job.Key] = state;
        }

        Raise();
    }

    // The job leaves the queue with its final state (none: forget it).
    private void Finish(Job job, VoiceGenState? state)
    {
        lock (_gate)
        {
            if (!_queue.Remove(job)) return;
            if (state is null) _states.Remove(job.Key);
            else _states[job.Key] = state;
            SaveQueue();
        }

        Raise();
    }

    private DateTimeOffset Now => time.GetUtcNow();

    private void TellRadio() => radio.NotifyPackChanged();

    private void Raise() => Changed?.Invoke();

    private void Wake() => _wake.Release();

    private List<Job> ReadQueue()
    {
        try
        {
            return File.Exists(QueuePath) ? JsonSerializer.Deserialize<List<Job>>(File.ReadAllText(QueuePath), Json) ?? [] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning("Unreadable voice queue, starting empty: {Reason}", e.Message);
            return [];
        }
    }

    // Under _gate; through a temporary file, so a crash never leaves a broken queue.
    private void SaveQueue()
    {
        try
        {
            Directory.CreateDirectory(voices.VoicesFolder);
            var temp = QueuePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_queue, Json));
            File.Move(temp, QueuePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not save the voice queue: {Reason}", e.Message);
        }
    }

    /// <summary>For containers disposed synchronously: the same as <see cref="DisposeAsync"/> (nothing here needs a synchronisation context).</summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        installer.Changed -= Wake;
        _subscription?.Dispose();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await _loop.ConfigureAwait(false);
        if (_engine is not null) await _engine.Engine.DisposeAsync().ConfigureAwait(false);
        _engine = null;
        _stop.Dispose();
        _wake.Dispose();
        _engineLock.Dispose();
    }

    /// <summary>One queued pack (serialised to queue.json).</summary>
    private sealed class Job(string voiceId, string language)
    {
        public string VoiceId { get; } = voiceId;

        public string Language { get; } = language;

        public bool Paused { get; set; }

        /// <summary>Engine restarts in a row without a new recording (not saved).</summary>
        internal int Restarts { get; set; }

        internal (string, string) Key => (VoiceId, Language);

        internal bool Same(string voiceId, string language) => VoiceId == voiceId && Language == language;
    }

    private sealed class Running(Job job, CancellationTokenSource cancel)
    {
        public Job Job { get; } = job;

        public CancellationTokenSource Cancel { get; } = cancel;

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Progress straight into the job's state, and the radio told at most every RadioEvery.
    private sealed class Reporter(VoiceGenService service, Job job) : IProgress<VoiceGenProgress>
    {
        private DateTimeOffset _told = service.Now;

        private int _reports;

        public VoiceGenProgress? Last { get; private set; }

        /// <summary>A recording was made (the first report only tells where the job starts).</summary>
        public bool Recorded => _reports > 1;

        public void Report(VoiceGenProgress value)
        {
            _reports++;
            Last = value;
            service.Set(job, new VoiceGenState("generating", value, null));
            var now = service.Now;
            if (now - _told < RadioEvery || !service.IsActive(job)) return;
            _told = now;
            service.TellRadio();
        }
    }

    /// <summary>The one engine process, shared by the jobs and the sample check: one call at a time.</summary>
    private sealed class SharedEngine(IVoiceEngine engine)
    {
        public IVoiceEngine Engine { get; } = engine;

        public SemaphoreSlim Calls { get; } = new(1, 1);

        public string? Loaded { get; set; }
    }

    /// <summary>One user's view of the shared engine: its own voice is loaded again before it speaks when another was loaded meanwhile.</summary>
    private sealed class VoiceView(SharedEngine shared) : IVoiceEngine
    {
        private string? _sample;

        public Task<EngineHello> StartAsync(CancellationToken ct) => throw new NotSupportedException("The service starts the engine.");

        public async Task<double> LoadVoiceAsync(string sampleFile, CancellationToken ct)
        {
            await shared.Calls.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                shared.Loaded = null;
                var seconds = await shared.Engine.LoadVoiceAsync(sampleFile, ct).ConfigureAwait(false);
                shared.Loaded = _sample = sampleFile;
                return seconds;
            }
            finally
            {
                shared.Calls.Release();
            }
        }

        public async Task<SayResult> SayAsync(string text, string language, string outFile, double speed, double expression, CancellationToken ct)
        {
            await shared.Calls.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_sample is { } sample && shared.Loaded != sample)
                {
                    await shared.Engine.LoadVoiceAsync(sample, ct).ConfigureAwait(false);
                    shared.Loaded = sample;
                }

                return await shared.Engine.SayAsync(text, language, outFile, speed, expression, ct).ConfigureAwait(false);
            }
            finally
            {
                shared.Calls.Release();
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
