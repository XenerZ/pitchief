using PitChief.Core.Radio;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

public sealed class PhrasePackTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
    private readonly LogSink<PhrasePack> _log = new();

    private static RadioCall GapAhead(double seconds)
        => new([new Phrase(PhraseIds.EngGapAhead), new Seconds(seconds)], RadioPriority.Normal, At);

    [Fact]
    public void Resolve_expands_a_call_into_clips_in_order()
    {
        using var folder = new VoicePackFolder(["eng_gap_ahead", "gap_1_2", "unit_s_few"]);
        var pack = PhrasePack.Load(folder.Path, _log);

        var clips = pack.Resolve(GapAhead(1.2));

        Assert.NotNull(clips);
        Assert.Equal(["eng_gap_ahead", "gap_1_2", "unit_s_few"], clips!.Select(c => c.Id));
        Assert.True(File.Exists(clips[0].File));
        Assert.Equal("pl", pack.Language);
        Assert.Equal(22050, pack.SampleRate);
        Assert.True(pack.IsComplete);
    }

    [Fact]
    public void A_missing_file_skips_the_whole_call_and_logs_once()
    {
        using var folder = new VoicePackFolder(["eng_gap_ahead", "gap_1_2", "unit_s_few"], missingFiles: ["gap_1_2"]);
        var pack = PhrasePack.Load(folder.Path, _log);

        Assert.Null(pack.Resolve(GapAhead(1.2)));
        Assert.Null(pack.Resolve(GapAhead(1.2)));

        Assert.False(pack.IsComplete);
        Assert.Contains("gap_1_2", pack.Missing);
        Assert.Single(_log.Entries, e => e.Message.Contains("gap_1_2"));
    }

    [Fact]
    public void An_id_not_in_the_manifest_skips_the_call()
    {
        using var folder = new VoicePackFolder(["eng_gap_ahead"]);
        var pack = PhrasePack.Load(folder.Path, _log);

        Assert.Null(pack.Resolve(GapAhead(1.2)));
    }

    [Fact]
    public void A_missing_or_broken_manifest_gives_an_empty_pack()
    {
        var missing = PhrasePack.Load(Path.Combine(Path.GetTempPath(), "pitchief-no-such-pack-" + Guid.NewGuid()), _log);
        using var folder = new VoicePackFolder(["spot_left"]);
        File.WriteAllText(Path.Combine(folder.Path, "phrases.json"), "{ not json");
        var broken = PhrasePack.Load(folder.Path, _log);

        Assert.Same(PhrasePack.Empty, missing);
        Assert.Same(PhrasePack.Empty, broken);
        Assert.Null(broken.Resolve(new RadioCall([new Phrase(PhraseIds.SpotLeft)], RadioPriority.Spotter, At)));
        Assert.Equal(2, _log.Entries.Count);
    }
}
