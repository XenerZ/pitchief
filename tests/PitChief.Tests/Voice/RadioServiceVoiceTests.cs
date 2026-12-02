using PitChief.Core;
using PitChief.Core.Radio;
using PitChief.Tests.Fakes;
using PitChief.Tests.Radio;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>The radio speaks the active voice; a call that voice cannot say whole comes from the built-in voice.</summary>
public sealed class RadioServiceVoiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-radio-voice-" + Guid.NewGuid().ToString("N"));
    private readonly FakeAudioOutput _audio = new();
    private readonly ManualTimeProvider _time = new(RadioScenes.Start);
    private readonly LogSink<RadioService> _log = new();
    private readonly AppSettingsStore _settings;
    private readonly VoiceLibrary _voices;

    public RadioServiceVoiceTests()
    {
        Directory.CreateDirectory(_root);
        _settings = new AppSettingsStore(Path.Combine(_root, "settings.json"));
        _voices = new VoiceLibrary(Path.Combine(_root, "voices"), Path.Combine(_root, "app-voice"), _time);
        Pack(_voices.PackFolder(VoiceInfo.BuiltInId, "pl"), PhraseIds.SpotLeft, PhraseIds.SpotClear, PhraseIds.EngGapAhead, "gap_1_2", "unit_s_few");
        Pack(_voices.PackFolder(VoiceInfo.BuiltInId, "en"), PhraseIds.SpotLeft, PhraseIds.SpotClear);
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

    private VoiceInfo OwnVoice(params string[] ids)
    {
        var sample = Path.Combine(_root, "sample.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        var voice = _voices.Add("Ja", sample, consent: true);
        Pack(_voices.PackFolder(voice.Id, "pl"), ids);
        _settings.Save(_settings.Load() with { ActiveVoice = voice.Id });
        return voice;
    }

    private RadioService Service()
    {
        var service = new RadioService(new FakeRaceStateStream(), new FakeFieldService(), _settings, _audio, _time, _log, _voices)
        {
            Delay = (_, _) => Task.CompletedTask,
        };
        service.Reload();
        return service;
    }

    private RadioCall Left() => new([new Phrase(PhraseIds.SpotLeft)], RadioPriority.Spotter, _time.Now);

    private RadioCall Gap() => new([new Phrase(PhraseIds.EngGapAhead), new Seconds(1.2)], RadioPriority.Urgent, _time.Now);

    private bool FromVoice(string file, string voiceId) => file.StartsWith(_voices.VoiceFolder(voiceId), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task The_active_voice_says_the_call()
    {
        var voice = OwnVoice(PhraseIds.SpotLeft);
        var service = Service();

        service.Queue.Enqueue(Left());
        await service.StepAsync(CancellationToken.None);

        Assert.True(FromVoice(Assert.Single(_audio.PlayedFiles), voice.Id));
        Assert.Equal("Ja", service.ActiveVoiceName);
    }

    [Fact]
    public async Task A_call_the_active_voice_cannot_say_whole_comes_from_the_built_in_voice()
    {
        OwnVoice(PhraseIds.EngGapAhead, "unit_s_few"); // no "gap_1_2" yet
        var service = Service();

        service.Queue.Enqueue(Gap());
        await service.StepAsync(CancellationToken.None);

        Assert.Equal(3, _audio.PlayedFiles.Count);
        Assert.All(_audio.PlayedFiles, f => Assert.True(FromVoice(f, VoiceInfo.BuiltInId), f));
    }

    [Fact]
    public async Task A_missing_active_voice_falls_back_without_logging_each_call()
    {
        _settings.Save(new AppSettings { ActiveVoice = "gone-1234" });
        var service = Service();

        for (var i = 0; i < 3; i++)
        {
            service.Queue.Enqueue(Left());
            await service.StepAsync(CancellationToken.None);
        }

        Assert.Equal(3, _audio.PlayedFiles.Count);
        Assert.All(_audio.PlayedFiles, f => Assert.True(FromVoice(f, VoiceInfo.BuiltInId)));
        Assert.Equal("Piper mc_speech", service.ActiveVoiceName);
        Assert.DoesNotContain(_log.Entries, e => e.Message.Contains("no clip", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_language_without_a_pack_of_the_active_voice_uses_the_built_in_voice()
    {
        // Review Focus 5: the own voice has only Polish; the user switches the voice to English.
        OwnVoice(PhraseIds.SpotLeft);
        _settings.Save(_settings.Load() with { VoiceLanguage = "en" });
        var service = Service();

        service.Queue.Enqueue(Left());
        await service.StepAsync(CancellationToken.None);

        var file = Assert.Single(_audio.PlayedFiles);
        Assert.True(FromVoice(file, VoiceInfo.BuiltInId));
        Assert.Contains(Path.DirectorySeparatorChar + "en" + Path.DirectorySeparatorChar, file);
    }

    [Fact]
    public async Task NotifyPackChanged_picks_up_new_recordings()
    {
        var voice = OwnVoice(PhraseIds.SpotClear);
        var service = Service();
        Pack(_voices.PackFolder(voice.Id, "pl"), PhraseIds.SpotClear, PhraseIds.SpotLeft);

        service.NotifyPackChanged();
        service.Queue.Enqueue(Left());
        await service.StepAsync(CancellationToken.None);

        Assert.True(FromVoice(Assert.Single(_audio.PlayedFiles), voice.Id));
    }
}
