namespace PitChief.SimHub;

/// <summary>
/// How often SimHub's data actually changes, from its own packet times (not from how often PitChief asks): the
/// median gap between distinct packets of the last 2 s, snapped to a common rate (10/15/20/30/60 Hz) within 20%.
/// SimHub Free updates at 10 Hz, a licence at 60 Hz (step 0).
/// </summary>
public sealed class SimHubRateDetector
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(2);
    private static readonly double[] Common = [10, 15, 20, 30, 60];

    private readonly Queue<DateTimeOffset> _packets = new();
    private DateTimeOffset? _last;

    /// <summary>Null until three distinct packets were seen.</summary>
    public double? Hz { get; private set; }

    /// <summary>Records a packet; false when it repeats the previous one.</summary>
    public bool Observe(DateTimeOffset packetTime)
    {
        if (_last == packetTime) return false;

        // A pause (menu, SimHub closed) is not a rate: start measuring again and keep the last rate meanwhile.
        if (_last is { } previous && packetTime - previous > Window) _packets.Clear();
        _last = packetTime;

        _packets.Enqueue(packetTime);
        while (_packets.Count > 3 && packetTime - _packets.Peek() > Window) _packets.Dequeue();
        Hz = Estimate();
        return true;
    }

    private double? Estimate()
    {
        if (_packets.Count < 3) return Hz;

        var times = _packets.ToArray();
        var gaps = new double[times.Length - 1];
        for (var i = 1; i < times.Length; i++) gaps[i - 1] = (times[i] - times[i - 1]).TotalMilliseconds;
        Array.Sort(gaps);
        var median = gaps[gaps.Length / 2];
        if (median <= 0) return Hz;

        var hz = 1000 / median;
        if (hz < 1) return Hz;
        var nearest = Common.MinBy(c => Math.Abs(hz - c));
        return Math.Abs(hz - nearest) / nearest <= 0.2 ? nearest : Math.Round(hz);
    }
}
