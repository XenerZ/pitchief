using System.IO.MemoryMappedFiles;
using PitChief.Bridge.SharedMemory;

namespace PitChief.Tests.Bridge;

public sealed class SharedMemoryReaderTests
{
    private static readonly DateTime T0 = new(2026, 10, 30, 20, 29, 18, DateTimeKind.Utc);

    private static FakePhrase Phrase(int second, string text, string voice = "Jim (default)", int type = 1)
        => new(0, T0.AddSeconds(second).ToFileTimeUtc(), voice, text, type);

    [Fact]
    public void Returns_null_when_region_missing()
    {
        using var reader = new SharedMemoryReader(FakeSharedMemoryWriter.UniqueRegionName());

        Assert.Null(reader.TryRead());
    }

    [Fact]
    public void Reads_counters_and_phrases_written_in_CrewChief_layout()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var writer = new FakeSharedMemoryWriter(name);
        writer.Tick(40);
        writer.Tick(40);
        writer.Tick(40);
        writer.SetLastPhraseIndex(1, 2);
        writer.SetPlaying(true);
        writer.WritePhrases(
            Phrase(0, "Radio check", "Jim (default)", 1),
            Phrase(5, "Box this lap", "Bart", 0));
        using var reader = new SharedMemoryReader(name);

        var snapshot = reader.TryRead();

        Assert.NotNull(snapshot);
        Assert.Equal(2, snapshot.UpdateStatus);
        Assert.Equal(40, snapshot.TickRate);
        Assert.Equal(3L, snapshot.TickCount);
        Assert.Equal(1, snapshot.LastPhraseIndex);
        Assert.True(snapshot.IsPlaying);
        Assert.Equal(2, snapshot.Phrases.Count);

        var first = snapshot.Phrases[0];
        Assert.Equal("Radio check", first.Text);
        Assert.Equal("Jim (default)", first.VoiceName);
        Assert.Equal(PhraseVoice.Spotter, first.Voice);
        Assert.Equal(0, first.SequenceId);
        Assert.Equal(new DateTimeOffset(T0, TimeSpan.Zero), first.Time);

        var second = snapshot.Phrases[1];
        Assert.Equal("Box this lap", second.Text);
        Assert.Equal("Bart", second.VoiceName);
        Assert.Equal(PhraseVoice.Chief, second.Voice);
        Assert.Equal(new DateTimeOffset(T0.AddSeconds(5), TimeSpan.Zero), second.Time);
    }

    [Fact]
    public void Reads_polish_and_unicode_phrase_text()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var writer = new FakeSharedMemoryWriter(name);
        const string polish = "Zażółć gęślą jaźń — boks za dwa okrążenia";
        const string emoji = "Świetna robota \U0001F3C1";
        writer.WritePhrases(Phrase(0, polish, "Zdzisław", 0), Phrase(1, emoji, "Jim", 2));
        using var reader = new SharedMemoryReader(name);

        var snapshot = reader.TryRead();

        Assert.NotNull(snapshot);
        Assert.Equal(polish, snapshot.Phrases[0].Text);
        Assert.Equal("Zdzisław", snapshot.Phrases[0].VoiceName);
        Assert.Equal(emoji, snapshot.Phrases[1].Text);
        Assert.Equal(PhraseVoice.You, snapshot.Phrases[1].Voice);
    }

    [Fact]
    public void Reopens_region_after_it_appears()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var reader = new SharedMemoryReader(name);
        Assert.Null(reader.TryRead());

        using (var writer = new FakeSharedMemoryWriter(name))
        {
            writer.Tick();
            var snapshot = reader.TryRead();
            Assert.NotNull(snapshot);
            Assert.Equal(1L, snapshot.TickCount);
        }

        // CrewChief exited: the region is gone, so the reader reports null again ...
        Assert.Null(reader.TryRead());

        // ... and picks up a recreated region (CrewChief restart) on the next call.
        using var restarted = new FakeSharedMemoryWriter(name);
        restarted.SetTickCount(7);
        var again = reader.TryRead();
        Assert.NotNull(again);
        Assert.Equal(7L, again.TickCount);
    }

    [Fact]
    public void Finds_variables_by_name_not_by_fixed_offset()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var writer = new FakeSharedMemoryWriter(name, reverseVariableOrder: true);
        writer.SetTickCount(12);
        writer.WritePhrases(Phrase(0, "Radio check"));
        using var reader = new SharedMemoryReader(name);

        var snapshot = reader.TryRead();

        Assert.NotNull(snapshot);
        Assert.Equal(12L, snapshot.TickCount);
        Assert.Equal("Radio check", Assert.Single(snapshot.Phrases).Text);
    }

    [Fact]
    public void Phrase_text_ends_at_the_first_NUL_and_empty_slots_are_skipped()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var writer = new FakeSharedMemoryWriter(name);
        writer.WritePhrases(Phrase(0, "Short"));
        // Leftover bytes after the terminator, as when a shorter phrase overwrites a longer one.
        writer.WriteRawPhraseText(0, System.Text.Encoding.Unicode.GetBytes("Short\0leftover"));
        using var reader = new SharedMemoryReader(name);

        var snapshot = reader.TryRead();

        Assert.NotNull(snapshot);
        Assert.Equal("Short", Assert.Single(snapshot.Phrases).Text);
    }

    [Fact]
    public void Unknown_voice_type_maps_to_chief()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var writer = new FakeSharedMemoryWriter(name);
        writer.WritePhrases(Phrase(0, "Hello", "Someone", 99));
        using var reader = new SharedMemoryReader(name);

        var snapshot = reader.TryRead();

        Assert.NotNull(snapshot);
        Assert.Equal(PhraseVoice.Chief, Assert.Single(snapshot.Phrases).Voice);
    }

    [Fact]
    public void Returns_null_when_region_header_is_not_initialised()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var blank = MemoryMappedFile.CreateOrOpen(name, 4096, MemoryMappedFileAccess.ReadWrite);
        using var reader = new SharedMemoryReader(name);

        Assert.Null(reader.TryRead());
    }

    [Fact]
    public void Returns_null_instead_of_throwing_when_header_points_outside_the_region()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var garbage = MemoryMappedFile.CreateOrOpen(name, 4096, MemoryMappedFileAccess.ReadWrite);
        using (var view = garbage.CreateViewAccessor())
        {
            view.Write(0, 1);
            view.Write(4, 11);          // numVars
            view.Write(8, 1_000_000);   // varHeaderOffset beyond the region
            view.Write(12, 2_000_000);  // bufOffset beyond the region
        }
        using var reader = new SharedMemoryReader(name);

        Assert.Null(reader.TryRead());
    }

    [Fact]
    public void Returns_null_after_dispose()
    {
        var name = FakeSharedMemoryWriter.UniqueRegionName();
        using var writer = new FakeSharedMemoryWriter(name);
        var reader = new SharedMemoryReader(name);
        Assert.NotNull(reader.TryRead());

        reader.Dispose();

        Assert.Null(reader.TryRead());
    }
}
