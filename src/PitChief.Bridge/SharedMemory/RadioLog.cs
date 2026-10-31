namespace PitChief.Bridge.SharedMemory;

/// <summary>One line of the radio log.</summary>
public sealed record RadioEntry(DateTimeOffset Time, PhraseVoice Voice, string VoiceName, string Text);

/// <summary>
/// Rolling log of what CrewChief said, fed by <see cref="Ingest"/> with successive snapshots. Real CrewChief writes
/// <c>phraseSequenceIds</c> as 0 always, so a phrase is recognised by (time, voice name, text): identical text with a
/// different time is a new entry. The first snapshot adds the phrases already in the ring buffer. Thread-safe.
/// </summary>
public sealed class RadioLog
{
    private const int SeenKeyLimit = 50;

    private readonly record struct PhraseKey(long TimeTicks, string VoiceName, string Text);

    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly List<RadioEntry> _entries = [];
    private readonly Queue<PhraseKey> _seenOrder = new();
    private readonly HashSet<PhraseKey> _seen = [];

    public RadioLog(int capacity = 200)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    /// <summary>Raised (outside any lock) for every entry added, in time order.</summary>
    public event Action<RadioEntry>? Added;

    /// <summary>A copy of the current entries, oldest first.</summary>
    public IReadOnlyList<RadioEntry> Entries
    {
        get
        {
            lock (_gate) return _entries.ToArray();
        }
    }

    /// <summary>Removes all entries and forgets the phrases seen, so the same phrases count as new again.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _seen.Clear();
            _seenOrder.Clear();
        }
    }

    public void Ingest(CrewChiefSharedSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        List<RadioEntry> added = [];
        lock (_gate)
        {
            // Stable sort: slot order breaks ties between equal times.
            foreach (var phrase in snapshot.Phrases.Where(IsPopulated).OrderBy(p => p.Time))
            {
                var key = new PhraseKey(phrase.Time.UtcTicks, phrase.VoiceName, phrase.Text);
                if (!_seen.Add(key)) continue;

                _seenOrder.Enqueue(key);
                while (_seenOrder.Count > SeenKeyLimit) _seen.Remove(_seenOrder.Dequeue());

                var entry = new RadioEntry(phrase.Time, phrase.Voice, phrase.VoiceName, phrase.Text);
                _entries.Add(entry);
                added.Add(entry);
            }

            if (_entries.Count > _capacity) _entries.RemoveRange(0, _entries.Count - _capacity);
        }

        var handler = Added;
        if (handler is null) return;
        foreach (var entry in added) handler(entry);
    }

    // Empty ring-buffer slots have FileTime 0 (which maps to a time before the year 1700) and no text.
    private static bool IsPopulated(SharedPhrase phrase) =>
        phrase.Time.UtcTicks > DateTimeOffset.FromFileTime(0).UtcTicks && !string.IsNullOrEmpty(phrase.Text);
}
