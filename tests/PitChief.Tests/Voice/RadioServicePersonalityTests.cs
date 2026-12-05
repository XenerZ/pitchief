using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Core.Radio;
using PitChief.Tests.Fakes;
using PitChief.Tests.Radio;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>The radio says the active voice's own phrases: follow-ups after moments, asides when idle (S4a3).</summary>
public sealed class RadioServicePersonalityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-radio-personality-" + Guid.NewGuid().ToString("N"));
    private readonly FakeAudioOutput _audio = new();
    private readonly ManualTimeProvider _time = new(RadioScenes.Start);
    private readonly AppSettingsStore _settings;
    private readonly VoiceLibrary _voices;
    private readonly FakeRaceStateStream _stream = new();
    private double _random;

    public RadioServicePersonalityTests()
    {
        Directory.CreateDirectory(_root);
        _settings = new AppSettingsStore(Path.Combine(_root, "settings.json"));
        _settings.Save(_settings.Load() with { VoiceLanguage = "pl" });
        _voices = new VoiceLibrary(Path.Combine(_root, "voices"), Path.Combine(_root, "app-voice"), _time);
        Pack(_voices.PackFolder(VoiceInfo.BuiltInId, "pl"), PhraseIds.SpotLeft, PhraseIds.SpotClear, PhraseIds.EngBestLap, "custom/1");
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

    private static void Pack(string folder, params string[] ids)
    {
        using var pack = new VoicePackFolder(ids);
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(pack.Path)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
    }

    // An own voice with these phrases (recorded: every one of them, unless listed in missing) made active.
    private VoiceInfo OwnVoice(string name, Chattiness level, IReadOnlyList<CustomPhrase> phrases, params string[] missing)
    {
        var sample = Path.Combine(_root, "sample.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        var voice = _voices.SavePhrases(_voices.Add(name, sample, consent: true).Id, level, phrases);
        Pack(_voices.PackFolder(voice.Id, "pl"), [.. voice.CustomPhrases.Select(p => p.Id).Except(missing), PhraseIds.SpotLeft]);
        _settings.Save(_settings.Load() with { ActiveVoice = voice.Id });
        return voice;
    }

    private static CustomPhrase FollowUp(params PhraseMoment[] moments) => new("", "Pyszności!", CustomPhraseKind.FollowUp, moments, "pl");

    private static CustomPhrase Aside(string text = "Rozmaryn.") => new("", text, CustomPhraseKind.Aside, [], "pl");

    private RadioService Service()
    {
        var service = new RadioService(_stream, new FakeFieldService(), _settings, _audio, _time, new LogSink<RadioService>(), _voices)
        {
            Delay = (_, _) => Task.CompletedTask,
            Personality = new VoicePersonality(() => _random, _time),
        };
        service.Reload();
        service.Calm = true;
        return service;
    }

    private RadioCall Call(string id, RadioPriority priority = RadioPriority.Normal) => new([new Phrase(id)], priority, _time.Now);

    private bool PlayedOwn(VoiceInfo voice) => _audio.PlayedFiles.Any(f => f.StartsWith(_voices.VoiceFolder(voice.Id), StringComparison.OrdinalIgnoreCase) && f.Contains("custom__", StringComparison.Ordinal));

    private void InSession(RadioService service) => service.OnState(RaceState.Empty with { InSession = true });

    [Fact]
    public async Task A_follow_up_is_said_after_its_moment()
    {
        var voice = OwnVoice("Ja", Chattiness.Often, [FollowUp(PhraseMoment.PersonalBest)]);
        var service = Service();

        service.Queue.Enqueue(Call(PhraseIds.EngBestLap));
        await service.StepAsync(CancellationToken.None);
        await service.StepAsync(CancellationToken.None);

        Assert.Equal(2, _audio.PlayedFiles.Count);
        Assert.True(PlayedOwn(voice));
        Assert.EndsWith("custom__1__1.wav", _audio.PlayedFiles[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cut_call_gets_no_follow_up()
    {
        var voice = OwnVoice("Ja", Chattiness.Often, [FollowUp(PhraseMoment.PersonalBest)]);
        var service = Service();
        _audio.AfterPlay = _ => service.Queue.Enqueue(Call(PhraseIds.SpotLeft, RadioPriority.Spotter));

        service.Queue.Enqueue(new RadioCall([new Phrase(PhraseIds.EngBestLap), new Phrase(PhraseIds.EngBestLap)], RadioPriority.Normal, _time.Now));
        await service.StepAsync(CancellationToken.None);
        _audio.AfterPlay = null;
        await service.StepAsync(CancellationToken.None);
        await service.StepAsync(CancellationToken.None);

        Assert.False(PlayedOwn(voice));
    }

    [Fact]
    public async Task A_waiting_spotter_call_goes_before_a_follow_up_and_the_follow_up_expires()
    {
        var voice = OwnVoice("Ja", Chattiness.Often, [FollowUp(PhraseMoment.PersonalBest)]);
        var service = Service();
        service.Queue.Enqueue(Call(PhraseIds.EngBestLap));
        await service.StepAsync(CancellationToken.None);

        service.Queue.Enqueue(Call(PhraseIds.SpotLeft, RadioPriority.Spotter));
        await service.StepAsync(CancellationToken.None);
        _time.Advance(VoicePersonality.OwnPhraseLife);
        await service.StepAsync(CancellationToken.None);

        Assert.EndsWith("spotter__car_left__1.wav", _audio.PlayedFiles[1], StringComparison.Ordinal);
        Assert.False(PlayedOwn(voice));
    }

    [Fact]
    public async Task An_own_phrase_missing_in_the_pack_is_not_said_by_the_built_in_voice()
    {
        OwnVoice("Ja", Chattiness.Often, [FollowUp(PhraseMoment.PersonalBest)], missing: "custom/1");
        var service = Service();

        service.Queue.Enqueue(Call(PhraseIds.EngBestLap));
        await service.StepAsync(CancellationToken.None);
        service.Queue.Enqueue(Call("custom/1"));
        await service.StepAsync(CancellationToken.None);

        Assert.Single(_audio.PlayedFiles);
        Assert.DoesNotContain(_audio.PlayedFiles, f => f.Contains("custom__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_aside_comes_when_idle_in_a_session()
    {
        _random = 0.5;
        var voice = OwnVoice("Ja", Chattiness.Often, [Aside()]);
        var service = Service();
        InSession(service);

        await service.StepAsync(CancellationToken.None);
        Assert.Empty(_audio.PlayedFiles);
        _time.Advance(TimeSpan.FromSeconds(63));
        await service.StepAsync(CancellationToken.None);

        Assert.True(PlayedOwn(voice));
    }

    [Fact]
    public async Task No_aside_without_the_own_engineer_or_outside_a_session()
    {
        _random = 0.5;
        var voice = OwnVoice("Ja", Chattiness.Often, [Aside()]);
        var service = Service();
        _time.Advance(TimeSpan.FromSeconds(63));
        await service.StepAsync(CancellationToken.None);   // not in a session

        _settings.Save(_settings.Load() with { OwnEngineer = false });
        service.Reload();
        service.Calm = true;
        InSession(service);
        await service.StepAsync(CancellationToken.None);   // engineer off

        Assert.False(PlayedOwn(voice));
    }

    [Fact]
    public async Task No_aside_within_twenty_seconds_of_a_call()
    {
        _random = 0.5;
        var voice = OwnVoice("Ja", Chattiness.Often, [Aside()]);
        var service = Service();
        InSession(service);
        _time.Advance(TimeSpan.FromSeconds(55));
        service.Queue.Enqueue(Call(PhraseIds.EngBestLap));
        await service.StepAsync(CancellationToken.None);

        _time.Advance(TimeSpan.FromSeconds(10));
        await service.StepAsync(CancellationToken.None);
        Assert.False(PlayedOwn(voice));
        _time.Advance(TimeSpan.FromSeconds(11));
        await service.StepAsync(CancellationToken.None);

        Assert.True(PlayedOwn(voice));
    }

    [Fact]
    public async Task Switching_the_active_voice_switches_the_phrases()
    {
        _random = 0.5;
        var first = OwnVoice("Pierwszy", Chattiness.Often, [Aside("jeden")]);
        var second = OwnVoice("Drugi", Chattiness.Often, [Aside("dwa")]);
        _settings.Save(_settings.Load() with { ActiveVoice = first.Id });
        var service = Service();
        InSession(service);

        _settings.Save(_settings.Load() with { ActiveVoice = second.Id });
        service.Reload();
        _time.Advance(TimeSpan.FromSeconds(63));
        await service.StepAsync(CancellationToken.None);

        Assert.True(PlayedOwn(second));
        Assert.False(PlayedOwn(first));
    }

    [Fact]
    public async Task A_pack_reload_racing_a_voice_switch_never_brings_the_old_voice_back()
    {
        // Audit 2: the generation thread's reload read the settings from before the switch and finished after it.
        var first = OwnVoice("Pierwszy", Chattiness.Often, [Aside("jeden")]);
        var second = OwnVoice("Drugi", Chattiness.Often, [Aside("dwa")]);
        var service = Service();
        for (var i = 0; i < 300; i++)
        {
            var from = i % 2 == 0 ? first : second;
            var to = i % 2 == 0 ? second : first;
            _settings.Save(_settings.Load() with { ActiveVoice = from.Id });
            service.Reload();
            using var go = new ManualResetEventSlim();
            var reload = Task.Run(() =>
            {
                go.Wait();
                service.NotifyPackChanged();
            });
            _settings.Save(_settings.Load() with { ActiveVoice = to.Id });
            go.Set();
            service.Reload();
            await reload;

            Assert.Equal(to.Name, service.ActiveVoiceName);
        }
    }

    [Fact]
    public async Task An_own_phrase_queued_when_the_voice_changes_is_dropped()
    {
        // Review I3: ids are numbered per voice, so custom/1 of the old voice would be said as custom/1 of the new one.
        var first = OwnVoice("Pierwszy", Chattiness.Often, [FollowUp(PhraseMoment.PersonalBest)]);
        var second = OwnVoice("Drugi", Chattiness.Often, [Aside("dwa")]);
        _settings.Save(_settings.Load() with { ActiveVoice = first.Id });
        var service = Service();
        service.Queue.Enqueue(Call(PhraseIds.EngBestLap));
        await service.StepAsync(CancellationToken.None);   // the follow-up custom/1 of the first voice waits now

        _settings.Save(_settings.Load() with { ActiveVoice = second.Id });
        service.Reload();
        service.Calm = true;
        await service.StepAsync(CancellationToken.None);

        Assert.False(PlayedOwn(second));
        Assert.False(PlayedOwn(first));
    }

    [Fact]
    public async Task A_pack_still_being_generated_is_already_used_by_the_radio()
    {
        // Robercik: "ready for driving" while the rest was generated, yet the voice test spoke with the built-in voice,
        // because the radio took only finished packs (no phrases.partial) since that marker was added.
        var voice = OwnVoice("Ja", Chattiness.Off, [Aside()]);
        File.WriteAllBytes(Path.Combine(_voices.PackFolder(voice.Id, "pl"), PhrasePack.PartialFile), []);
        var service = Service();

        service.Queue.Enqueue(Call(PhraseIds.SpotLeft, RadioPriority.Spotter));
        await service.StepAsync(CancellationToken.None);

        Assert.StartsWith(_voices.VoiceFolder(voice.Id), Assert.Single(_audio.PlayedFiles), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_edited_phrase_is_not_said_with_its_old_recording()
    {
        // Review I1: the radio kept the old recording in memory until the new one was generated.
        _random = 0.5;
        var voice = OwnVoice("Ja", Chattiness.Often, [Aside("stare")]);
        var service = Service();
        InSession(service);

        _voices.SavePhrases(voice.Id, Chattiness.Often, [voice.CustomPhrases[0] with { Text = "nowe" }]);
        service.NotifyPackChanged();
        _time.Advance(TimeSpan.FromSeconds(63));
        await service.StepAsync(CancellationToken.None);

        Assert.False(PlayedOwn(voice));
    }
}
