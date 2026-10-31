using PitChief.Bridge.SharedMemory;

namespace PitChief.Tests.Bridge;

public sealed class RadioLogTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 30, 20, 29, 18, TimeSpan.Zero);

    // CrewChief always publishes SequenceId = 0, so the log must not rely on it.
    private static SharedPhrase P(int second, string text, string voiceName = "Jim (default)",
        PhraseVoice voice = PhraseVoice.Spotter, int sequenceId = 0)
        => new(sequenceId, T0.AddSeconds(second), voiceName, text, voice);

    private static CrewChiefSharedSnapshot Snapshot(params SharedPhrase[] phrases)
        => new(UpdateStatus: 2, TickRate: 40, TickCount: 1, LastPhraseIndex: 0, Phrases: phrases, IsPlaying: false);

    [Fact]
    public void RadioLog_adds_only_new_phrases_in_time_order()
    {
        var log = new RadioLog();
        var added = new List<RadioEntry>();
        log.Added += added.Add;

        // Slot order is not time order; the log must emit by time.
        log.Ingest(Snapshot(P(10, "second"), P(5, "first")));
        log.Ingest(Snapshot(P(10, "second"), P(5, "first")));
        log.Ingest(Snapshot(P(10, "second"), P(5, "first"), P(20, "third")));

        Assert.Equal(new[] { "first", "second", "third" }, log.Entries.Select(e => e.Text));
        Assert.Equal(log.Entries, added);
        Assert.Equal(PhraseVoice.Spotter, log.Entries[0].Voice);
        Assert.Equal("Jim (default)", log.Entries[0].VoiceName);
        Assert.Equal(T0.AddSeconds(5), log.Entries[0].Time);
    }

    [Fact]
    public void RadioLog_treats_repeated_text_with_a_new_time_as_a_new_entry()
    {
        var log = new RadioLog();

        log.Ingest(Snapshot(P(1, "radio check")));
        log.Ingest(Snapshot(P(1, "radio check"), P(30, "radio check")));
        log.Ingest(Snapshot(P(1, "radio check"), P(30, "radio check"), P(60, "radio check")));

        Assert.Equal(3, log.Entries.Count);
    }

    [Fact]
    public void RadioLog_ignores_empty_slots()
    {
        var log = new RadioLog();
        var emptyTime = new SharedPhrase(0, DateTimeOffset.FromFileTime(0), "", "", PhraseVoice.Chief);
        var noTime = new SharedPhrase(0, DateTimeOffset.FromFileTime(0), "Bart", "text without time", PhraseVoice.Chief);
        var noText = new SharedPhrase(0, T0, "Bart", "", PhraseVoice.Chief);

        log.Ingest(Snapshot(emptyTime, noTime, noText));

        Assert.Empty(log.Entries);
    }

    [Fact]
    public void RadioLog_handles_ring_buffer_wraparound()
    {
        var log = new RadioLog();
        var ring = new SharedPhrase?[10];
        var written = 0;
        void Write(int n)
        {
            ring[written % 10] = P(n, $"phrase {n}");
            written++;
        }
        CrewChiefSharedSnapshot Current() => Snapshot(ring.Where(p => p is not null).Select(p => p!).ToArray());

        for (var n = 1; n <= 10; n++) Write(n);
        log.Ingest(Current());
        Write(11);
        log.Ingest(Current());
        Write(12);
        log.Ingest(Current());
        log.Ingest(Current());

        Assert.Equal(12, log.Entries.Count);
        Assert.Equal(Enumerable.Range(1, 12).Select(n => $"phrase {n}"), log.Entries.Select(e => e.Text));
    }

    [Fact]
    public void RadioLog_emits_a_burst_of_new_phrases_in_one_snapshot_in_time_order()
    {
        var log = new RadioLog();
        log.Ingest(Snapshot(P(1, "old")));

        // Two phrases landed between polls; the ring holds them out of time order.
        log.Ingest(Snapshot(P(30, "newer"), P(1, "old"), P(20, "new")));

        Assert.Equal(new[] { "old", "new", "newer" }, log.Entries.Select(e => e.Text));
    }

    [Fact]
    public void RadioLog_keeps_at_most_capacity_entries()
    {
        var log = new RadioLog(capacity: 3);
        var phrases = new List<SharedPhrase>();

        for (var n = 1; n <= 5; n++)
        {
            phrases.Add(P(n, $"phrase {n}"));
            log.Ingest(Snapshot(phrases.TakeLast(10).ToArray()));
        }

        Assert.Equal(new[] { "phrase 3", "phrase 4", "phrase 5" }, log.Entries.Select(e => e.Text));
    }

    [Fact]
    public void RadioLog_does_not_re_add_an_entry_evicted_by_capacity_while_it_is_still_in_the_ring()
    {
        var log = new RadioLog(capacity: 2);
        var all = Enumerable.Range(1, 5).Select(n => P(n, $"phrase {n}")).ToArray();

        log.Ingest(Snapshot(all));
        log.Ingest(Snapshot(all));

        Assert.Equal(new[] { "phrase 4", "phrase 5" }, log.Entries.Select(e => e.Text));
    }

    [Fact]
    public void RadioLog_rejects_non_positive_capacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RadioLog(0));
    }
}
