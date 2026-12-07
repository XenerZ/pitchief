using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Core.Radio;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Radio;

namespace PitChief.Voice;

public enum VoicePackStatus
{
    Ok,
    Incomplete,
    Missing,
}

/// <summary>
/// PitChief's radio: every race state goes through the spotter and the engineer (as the settings allow), their calls
/// wait in the <see cref="RadioQueue"/>, and a background loop says them with the recorded clips of the active voice
/// (<see cref="AppSettings.ActiveVoice"/>); a call that voice cannot say whole is said by the built-in voice (never a
/// mix of voices in one call). A call of higher priority cuts the one playing after its current clip. A lost audio device is logged once and retried after <see cref="AudioRetry"/>; nothing is ever synthesised.
/// </summary>
public sealed class RadioService(
    IRaceStateStream stream,
    IFieldService field,
    AppSettingsStore settingsStore,
    IAudioOutput audio,
    TimeProvider time,
    ILogger<RadioService> logger,
    VoiceLibrary voices) : IAsyncDisposable, IDisposable
{
    public static readonly TimeSpan ClipGap = TimeSpan.FromMilliseconds(40);
    public static readonly TimeSpan AudioRetry = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan LoopEvery = TimeSpan.FromMilliseconds(20);

    private readonly Spotter _spotter = new();
    private readonly Engineer _engineer = new();
    private readonly MotionTracker _motion = new();
    private readonly CancellationTokenSource _stop = new();
    private volatile AppSettings _settings = new();
    private volatile PhrasePack _pack = PhrasePack.Empty;
    private string? _packLanguage;
    private volatile PhrasePack? _active;
    private string? _activeKey;
    private volatile string _activeName = "";
    private IDisposable? _subscription;
    private Task? _loop;
    private readonly ConcurrentDictionary<string, bool> _unreadableLogged = new();
    private readonly Lock _playGate = new();
    private readonly Lock _loadGate = new();   // Reload (UI) and NotifyPackChanged (generation thread) must not interleave
    private RadioPriority? _playing;
    private CancellationTokenSource? _cutClip;
    private DateTimeOffset? _audioDownUntil;
    private DateTimeOffset _lastPlayedAt = DateTimeOffset.MinValue;
    private volatile bool _inSession;
    private bool _audioDownLogged;

    /// <summary>Raised when the pack or the settings were reloaded.</summary>
    public event Action? Changed;

    public VoicePackStatus PackStatus => ReferenceEquals(_pack, PhrasePack.Empty) ? VoicePackStatus.Missing
        : _pack.IsComplete ? VoicePackStatus.Ok : VoicePackStatus.Incomplete;

    /// <summary>The name of the voice the radio speaks with (the built-in one when no own voice is active).</summary>
    public string ActiveVoiceName => _activeName;

    internal RadioQueue Queue { get; } = new();

    /// <summary>Not cornering (from the player's path); normal calls wait for it.</summary>
    internal bool Calm { get; set; }

    /// <summary>The pause between clips; tests replace it.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = (span, ct) => Task.Delay(span, time, ct);

    /// <summary>An aside waits for this much quiet after the last call (spec S4a3 §5).</summary>
    public static readonly TimeSpan AsideQuiet = TimeSpan.FromSeconds(20);

    /// <summary>The active voice's own phrases: follow-ups and asides (S4a3); tests give it a fixed random source.</summary>
    internal VoicePersonality Personality { get; init; } = new(Random.Shared.NextDouble, time);

    public Task StartAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TurnSpotterOff();
        Reload();
        _subscription = stream.Subscribe(OnState, maxHz: 0);
        _loop = Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
        _ = Task.Run(() => SayHelloAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    // PitChief always starts with its own spotter off: the user turns it on when they want it.
    private void TurnSpotterOff()
    {
        try
        {
            var settings = settingsStore.Load();
            if (settings.OwnSpotter) settingsStore.Save(settings with { OwnSpotter = false });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Could not turn the own spotter off at start");
        }
    }

    // The voice test at launch: tells the user the voice and the output work.
    private async Task SayHelloAsync(CancellationToken ct)
    {
        try
        {
            if (!await TestAsync(ct).ConfigureAwait(false)) logger.LogInformation("The voice test at start could not play");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The voice test at start failed");
        }
    }

    /// <summary>Reads the settings again (after the Voice section saved them) and the pack if its language changed.</summary>
    public void Reload()
    {
        lock (_loadGate)
        {
            AppSettings settings;
            try
            {
                settings = settingsStore.Load();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(e, "Could not read the voice settings");
                settings = _settings;
            }

            _settings = settings;
            var language = settings.VoiceLanguage ?? settings.Language;
            if (language != _packLanguage)
            {
                _pack = PhrasePack.Load(voices.PackFolder(VoiceInfo.BuiltInId, language), logger);
                _packLanguage = language;
                if (!_pack.IsComplete && !ReferenceEquals(_pack, PhrasePack.Empty))
                    logger.LogWarning("Voice pack {Language} misses {Count} clips", language, _pack.Missing.Count);
            }

            LoadActive(settings, language, force: false);
            if (!settings.OwnSpotter) Queue.Clear();
        }

        Changed?.Invoke();
    }

    /// <summary>The active voice's pack got new recordings (the generation service calls this): load it again.</summary>
    public void NotifyPackChanged()
    {
        lock (_loadGate)
        {
            var settings = _settings;
            LoadActive(settings, settings.VoiceLanguage ?? settings.Language, force: true);
        }

        Changed?.Invoke();
    }

    // The own voice's pack for this language, or none (then the built-in voice says everything).
    private void LoadActive(AppSettings settings, string language, bool force)
    {
        var voice = settings.ActiveVoice is { } id && id != VoiceInfo.BuiltInId ? voices.Find(id) : null;
        _activeName = voice?.Name ?? voices.List()[0].Name;
        var key = voice is null ? null : voice.Id + "/" + language;
        if (force || key != _activeKey)
        {
            // Own phrases are numbered per voice: one still waiting belongs to the voice that is going away.
            if (key != _activeKey) Queue.RemoveWhere(VoicePersonality.IsOwn);
            _activeKey = key;
            _active = voice is not null && voices.HasRecordings(voice.Id, language) ? PhrasePack.Load(voices.PackFolder(voice.Id, language), logger) : null;
        }

        // The voice's own phrases may have changed even when the pack did not (they are re-read with the voice).
        var pack = _active;
        Personality.Use(voice, language, id => pack?.TryResolve(new RadioCall([new Phrase(id)], RadioPriority.Normal, default)) is not null);
    }

    // The whole call in the active voice, else the whole call in the built-in voice.
    // An own phrase only in the active voice; anything else whole in the active voice, else whole in the built-in one.
    private IReadOnlyList<PhraseClip>? Pick(RadioCall call)
        => VoicePersonality.IsOwn(call) ? _active?.TryResolve(call) : _active?.TryResolve(call) ?? _pack.Resolve(call);

    /// <summary>One race state (what the subscription delivers, on the bridge's thread).</summary>
    internal void OnState(RaceState state)
    {
        var now = time.GetUtcNow();
        _inSession = state.InSession;
        var settings = _settings;
        if (state.Player is { X: { } x, Z: { } z } player && _motion.Update(x, z, player.SpeedMs ?? 0, now) is { } motion)
            Calm = motion.Calm;

        if (settings.OwnSpotter)
        {
            foreach (var call in _spotter.Update(state)) Enqueue(call with { At = now });
        }

        if (settings.OwnEngineer)
        {
            foreach (var call in _engineer.Update(state, field.Current, now)) Enqueue(call with { At = now });
        }
    }

    /// <summary>
    /// Queues a call. A spotter call cuts a playing engineer call at once, mid-clip: CrewChief's engineer phrases last
    /// 2-3 s, longer than a spotter call lives. Other calls wait for the end of the current clip.
    /// </summary>
    internal void Enqueue(RadioCall call)
    {
        Queue.Enqueue(call);
        if (call.Priority != RadioPriority.Spotter) return;
        lock (_playGate)
        {
            if (_playing is { } playing && playing < RadioPriority.Spotter) _cutClip?.Cancel();
        }
    }

    /// <summary>Says the next waiting call, if any (one turn of the background loop).</summary>
    internal async Task StepAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (Queue.Count == 0 && _settings.OwnEngineer)
        {
            var idle = _inSession && Calm && now - _lastPlayedAt >= AsideQuiet;
            if (Personality.Aside(idle) is { } aside) Queue.Enqueue(aside);
        }

        if (Queue.Next(now, Calm) is not { } call) return;
        if (_audioDownUntil is { } until && now < until) return; // dropped: the device is still gone
        if (Pick(call) is not { } clips) return;

        var settings = _settings;
        using var cut = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_playGate)
        {
            _playing = call.Priority;
            _cutClip = cut;
        }

        try
        {
            for (var i = 0; i < clips.Count; i++)
            {
                if (i > 0)
                {
                    if (Queue.ShouldInterrupt(call.Priority)) return;
                    await Delay(ClipGap, cut.Token).ConfigureAwait(false);
                }

                _lastPlayedAt = time.GetUtcNow();
                if (!await PlayAsync(clips[i].File, settings, cut.Token).ConfigureAwait(false)) return;
                _lastPlayedAt = time.GetUtcNow();
            }

            // Said whole: an own phrase starts the minimum gap; anything else may get a follow-up.
            if (VoicePersonality.IsOwn(call)) Personality.Said(call);
            else if (Personality.AfterSaid(call) is { } followUp) Queue.Enqueue(followUp);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Cut by a spotter call: the rest of this call is dropped.
        }
        finally
        {
            lock (_playGate)
            {
                _playing = null;
                _cutClip = null;
            }
        }
    }

    /// <summary>"Lewa" … "czysto" on the chosen output; false when it could not play.</summary>
    public async Task<bool> TestAsync(CancellationToken ct)
    {
        var settings = _settings;
        var at = time.GetUtcNow();
        foreach (var id in new[] { PhraseIds.SpotLeft, PhraseIds.SpotClear })
        {
            if (Pick(new RadioCall([new Phrase(id)], RadioPriority.Spotter, at)) is not [var clip]) return false;
            if (id == PhraseIds.SpotClear) await Delay(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
            _audioDownUntil = null;
            if (!await PlayAsync(clip.File, settings, ct).ConfigureAwait(false)) return false;
        }

        return true;
    }

    /// <summary>Plays one recording of a voice (the phrases editor's ▶) on the chosen output; false when it is missing or could not play.</summary>
    public async Task<bool> PreviewAsync(string voiceId, string phraseId, string language, CancellationToken ct)
    {
        var file = Path.Combine(voices.PackFolder(voiceId, language), PhrasePack.FileName(phraseId, 1));
        if (!File.Exists(file)) return false;
        _audioDownUntil = null;
        return await PlayAsync(file, _settings, ct).ConfigureAwait(false);
    }

    private async Task<bool> PlayAsync(string file, AppSettings settings, CancellationToken ct)
    {
        try
        {
            await audio.PlayAsync(file, settings.AudioDevice, Math.Clamp(settings.RadioVolume, 0, 1), ct).ConfigureAwait(false);
            if (_audioDownLogged) logger.LogInformation("Audio output is back");
            _audioDownLogged = false;
            _audioDownUntil = null;
            return true;
        }
        catch (ClipUnreadableException e)
        {
            if (_unreadableLogged.TryAdd(e.File, true))
                logger.LogWarning("Voice clip {File} is unreadable ({Reason}); its calls are skipped", e.File, e.Message);
            return false;
        }
        catch (AudioUnavailableException e)
        {
            _audioDownUntil = time.GetUtcNow() + AudioRetry;
            if (!_audioDownLogged) logger.LogWarning("No audio output for the radio ({Reason}); retrying every {Seconds} s", e.Message, AudioRetry.TotalSeconds);
            _audioDownLogged = true;
            return false;
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await StepAsync(ct).ConfigureAwait(false);
                await Task.Delay(LoopEvery, time, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogError(e, "Radio loop failed; going on");
            }
        }
    }

    /// <summary>Stops without waiting for the loop (the containers of the host and of bUnit dispose synchronously).</summary>
    public void Dispose()
    {
        _subscription?.Dispose();
        _subscription = null;
        if (!_stop.IsCancellationRequested) _stop.Cancel();
    }

    public async ValueTask DisposeAsync()
    {
        _subscription?.Dispose();
        _subscription = null;
        if (!_stop.IsCancellationRequested) await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

    }
}
