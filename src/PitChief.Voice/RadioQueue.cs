using PitChief.Core.Radio;

namespace PitChief.Voice;

/// <summary>
/// Calls waiting to be said. The highest priority goes first, the oldest within it; stale calls are dropped unsaid;
/// normal calls wait for calm driving (not mid-corner); a call already waiting is not queued twice. Thread-safe.
/// </summary>
public sealed class RadioQueue
{
    private readonly List<RadioCall> _calls = [];
    private readonly object _gate = new();

    public int Count
    {
        get { lock (_gate) return _calls.Count; }
    }

    public void Enqueue(RadioCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        lock (_gate)
        {
            var key = call.Key;
            if (_calls.Any(c => c.Key == key)) return;
            _calls.Add(call);
        }
    }

    /// <summary>The next call to say now, or null; expired calls are removed on the way.</summary>
    public RadioCall? Next(DateTimeOffset now, bool calm)
    {
        lock (_gate)
        {
            _calls.RemoveAll(c => c.ExpiresAt <= now);
            var next = _calls
                .Where(c => calm || c.Priority > RadioPriority.Normal)
                .OrderByDescending(c => c.Priority)
                .ThenBy(c => c.At)
                .FirstOrDefault();
            if (next is not null) _calls.Remove(next);
            return next;
        }
    }

    /// <summary>A call of higher priority than the one playing is waiting: stop after the current clip.</summary>
    public bool ShouldInterrupt(RadioPriority playing)
    {
        lock (_gate) return _calls.Any(c => c.Priority > playing);
    }

    /// <summary>Drops every waiting call that matches (e.g. the old voice's own phrases when the voice changes).</summary>
    public void RemoveWhere(Func<RadioCall, bool> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        lock (_gate) _calls.RemoveAll(c => match(c));
    }

    public void Clear()
    {
        lock (_gate) _calls.Clear();
    }
}
