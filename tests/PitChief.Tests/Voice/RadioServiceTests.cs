using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Core.Race;
using PitChief.Core.Radio;
using PitChief.Tests.Fakes;
using PitChief.Tests.Radio;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

public sealed class RadioServiceTests : IDisposable
{
    private static readonly string[] PackIds =
        [PhraseIds.SpotLeft, PhraseIds.SpotClear, PhraseIds.SpotClearLeft, PhraseIds.EngGapAhead, "gap_1_2", "unit_s_few"];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-radio-" + Guid.NewGuid().ToString("N"));
    private readonly FakeAudioOutput _audio = new();
    private readonly FakeRaceStateStream _stream = new();
    private readonly FakeFieldService _field = new();
    private readonly ManualTimeProvider _time = new(RadioScenes.Start);
    private readonly LogSink<RadioService> _log = new();
    private readonly AppSettingsStore _settings;

    public RadioServiceTests()
    {
        Directory.CreateDirectory(_root);
        _settings = new AppSettingsStore(Path.Combine(_root, "settings.json"));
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

    private RadioService Service(bool withPack = true)
    {
        var voice = Path.Combine(_root, "voice");
        if (withPack)
        {
            using var pack = new VoicePackFolder(PackIds);
            CopyFolder(pack.Path, Path.Combine(voice, "pl"));
        }

        var service = new RadioService(_stream, _field, _settings, _audio, _time, _log, new VoiceLibrary(Path.Combine(_root, "voices"), voice, _time))
        {
            Delay = (_, _) => Task.CompletedTask,
        };
        service.Reload();
        return service;
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    /// <summary>Feeds the spotter a car coming alongside on the left at 3 s; the service clock follows the scene.</summary>
    private static void AlongsideOnTheLeft(RadioService service, ManualTimeProvider time, double until = 3.5)
    {
        for (var t = 0.0; t <= until; t += 0.033)
        {
            time.Now = RadioScenes.Start.AddSeconds(t);
            service.OnState(RadioScenes.State(t, 40 * t, 40, t < 3 ? [] : [RadioScenes.Rival("a", 3, 40 * t, 40)]));
        }
    }

    [Fact]
    public async Task A_car_alongside_plays_left_from_the_pack()
    {
        var service = Service();

        AlongsideOnTheLeft(service, _time);
        await service.StepAsync(CancellationToken.None);

        Assert.Equal([PhraseIds.SpotLeft], _audio.Played);
        Assert.Equal((null, 0.8), _audio.LastOptions);
    }

    [Fact]
    public async Task A_spotter_call_cuts_the_engineer_after_the_current_clip()
    {
        var service = Service();
        service.Queue.Enqueue(new RadioCall([new Phrase(PhraseIds.EngGapAhead), new Seconds(1.2)], RadioPriority.Normal, _time.Now));
        _audio.AfterPlay = name =>
        {
            if (name == PhraseIds.EngGapAhead) service.Queue.Enqueue(new RadioCall([new Phrase(PhraseIds.SpotLeft)], RadioPriority.Spotter, _time.Now));
        };

        service.Calm = true;
        await service.StepAsync(CancellationToken.None);
        await service.StepAsync(CancellationToken.None);

        Assert.Equal([PhraseIds.EngGapAhead, PhraseIds.SpotLeft], _audio.Played);
    }

    [Fact]
    public async Task Own_spotter_off_says_nothing_from_the_spotter()
    {
        _settings.Save(new AppSettings { OwnSpotter = false });
        var service = Service();

        AlongsideOnTheLeft(service, _time);
        await service.StepAsync(CancellationToken.None);

        Assert.Empty(_audio.Played);
    }

    [Fact]
    public async Task Starting_turns_the_own_spotter_off_and_plays_the_voice_test()
    {
        _settings.Save(new AppSettings { OwnSpotter = true });
        var service = Service();

        await service.StartAsync(CancellationToken.None);
        var until = DateTime.UtcNow.AddSeconds(5);
        while (_audio.Played.Count < 2 && DateTime.UtcNow < until) await Task.Delay(10);
        await service.DisposeAsync();

        Assert.False(_settings.Load().OwnSpotter);
        Assert.Equal([PhraseIds.SpotLeft, PhraseIds.SpotClear], _audio.Played);
    }

    [Fact]
    public async Task A_lost_audio_device_is_retried_not_thrown()
    {
        var service = Service();
        _audio.Unavailable = true;
        RadioCall Left() => new([new Phrase(PhraseIds.SpotLeft)], RadioPriority.Spotter, _time.Now);

        service.Queue.Enqueue(Left());
        await service.StepAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(2));
        service.Queue.Enqueue(Left());
        await service.StepAsync(CancellationToken.None);
        Assert.Equal(1, _audio.Attempts);

        _audio.Unavailable = false;
        _time.Advance(TimeSpan.FromSeconds(4));
        service.Queue.Enqueue(Left());
        await service.StepAsync(CancellationToken.None);

        Assert.Equal([PhraseIds.SpotLeft], _audio.Played);
        Assert.Single(_log.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("audio", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_missing_pack_reports_missing_and_stays_silent()
    {
        var service = Service(withPack: false);

        AlongsideOnTheLeft(service, _time);
        await service.StepAsync(CancellationToken.None);

        Assert.Equal(VoicePackStatus.Missing, service.PackStatus);
        Assert.Empty(_audio.Played);
    }

    [Fact]
    public async Task Test_plays_left_then_clear()
    {
        var service = Service();

        Assert.True(await service.TestAsync(CancellationToken.None));

        Assert.Equal([PhraseIds.SpotLeft, PhraseIds.SpotClear], _audio.Played);
        Assert.Equal(VoicePackStatus.Ok, service.PackStatus);
    }

    [Fact]
    public async Task A_spotter_call_cuts_a_long_engineer_clip_at_once()
    {
        // Final review: CrewChief's engineer phrases last 2–3 s, longer than a spotter call's 1 s life.
        var service = Service();
        _audio.Hold = PhraseIds.EngGapAhead;
        service.Calm = true;
        service.Enqueue(new RadioCall([new Phrase(PhraseIds.EngGapAhead), new Seconds(1.2)], RadioPriority.Normal, _time.Now));

        var step = service.StepAsync(CancellationToken.None);
        await _audio.Holding.Task.WaitAsync(TimeSpan.FromSeconds(5));
        service.Enqueue(new RadioCall([new Phrase(PhraseIds.SpotLeft)], RadioPriority.Spotter, _time.Now));
        await step.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StepAsync(CancellationToken.None);

        Assert.Equal([PhraseIds.EngGapAhead], _audio.Cut);
        Assert.Equal([PhraseIds.SpotLeft], _audio.Played);
    }

    [Fact]
    public async Task A_normal_call_does_not_cut_another_normal_call()
    {
        var service = Service();
        _audio.Hold = PhraseIds.EngGapAhead;
        service.Calm = true;
        service.Enqueue(new RadioCall([new Phrase(PhraseIds.EngGapAhead), new Seconds(1.2)], RadioPriority.Normal, _time.Now));

        var step = service.StepAsync(CancellationToken.None);
        await _audio.Holding.Task.WaitAsync(TimeSpan.FromSeconds(5));
        service.Enqueue(new RadioCall([new Phrase(PhraseIds.SpotClear)], RadioPriority.Normal, _time.Now));
        await Task.Delay(100);

        Assert.False(step.IsCompleted);
        Assert.Empty(_audio.Cut);
    }

    [Fact]
    public async Task A_broken_clip_skips_the_call_logs_once_and_keeps_the_device()
    {
        var service = Service();
        _audio.Unreadable.Add(PhraseIds.SpotLeft);

        for (var i = 0; i < 2; i++)
        {
            service.Enqueue(new RadioCall([new Phrase(PhraseIds.SpotLeft)], RadioPriority.Spotter, _time.Now));
            await service.StepAsync(CancellationToken.None);
        }

        service.Enqueue(new RadioCall([new Phrase(PhraseIds.SpotClear)], RadioPriority.Spotter, _time.Now));
        await service.StepAsync(CancellationToken.None);

        Assert.Equal([PhraseIds.SpotClear], _audio.Played);
        Assert.Single(_log.Entries, e => e.Message.Contains("unreadable", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(_log.Entries, e => e.Message.Contains("No audio output", StringComparison.Ordinal));
        Assert.False(await service.TestAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_started_service_stops_on_a_plain_dispose()
    {
        // The host's and bUnit's containers dispose singletons synchronously.
        var service = Service();
        await service.StartAsync(CancellationToken.None);
        Assert.Equal(1, _stream.SubscriberCount);

        ((IDisposable)service).Dispose();

        Assert.Equal(0, _stream.SubscriberCount);
    }

    [Fact]
    public async Task Calls_are_stamped_with_the_service_clock()
    {
        // A replayed recording carries old packet times; the call must not be stale on arrival.
        var service = Service();
        _time.Now = RadioScenes.Start.AddDays(3);
        for (var t = 0.0; t <= 3.5; t += 0.033)
        {
            _time.Now = RadioScenes.Start.AddDays(3).AddSeconds(t);
            service.OnState(RadioScenes.State(t, 40 * t, 40, t < 3 ? [] : [RadioScenes.Rival("a", 3, 40 * t, 40)]));
        }

        await service.StepAsync(CancellationToken.None);

        Assert.Equal([PhraseIds.SpotLeft], _audio.Played);
    }
}
