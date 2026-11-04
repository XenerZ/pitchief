using Microsoft.Extensions.Logging;
using PitChief.Telemetry.Ideal;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.Tests.Fakes;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Ideal;

public sealed class IdealLineServiceTests
{
    private const double R = 300;
    private static readonly DateTimeOffset At = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly StoredSession Session = new(1, "AssettoCorsa", "ks_monza66-junior", "Mazda MX5 Cup", "Race", "Bart", At, At, 0, null);

    private readonly FakeTelemetryStore _store = new();
    private readonly FakeTrackDataService _track = new();
    private readonly LogSink<IdealLineService> _log = new();

    private IdealLineService Service() => new(_track, _store, _log);

    /// <summary>A ring track of radius R, 12 m wide.</summary>
    private static TrackGeometry Ring(double width = 6)
    {
        const int n = 900;
        var line = new List<TrackPoint>();
        var left = new List<EdgePoint>();
        var right = new List<EdgePoint>();
        for (var i = 0; i < n; i++)
        {
            var a = 2 * Math.PI * i / n;
            var (c, s) = (Math.Cos(a), Math.Sin(a));
            line.Add(new TrackPoint((float)(R * a), (float)(R * c), (float)(R * s)));
            left.Add(new EdgePoint((float)((R + width) * c), (float)((R + width) * s)));
            right.Add(new EdgePoint((float)((R - width) * c), (float)((R - width) * s)));
        }
        return new TrackGeometry(line, left, right, 2 * Math.PI * R, TrackGeometrySource.GameFile);
    }

    [Fact]
    public async Task Service_builds_once_and_marks_estimated_without_laps()
    {
        _track.Data = new TrackData(Ring(), null, false);
        _store.Sessions.Add(Session);
        var service = Service();

        var first = await service.GetAsync(Session, 2 * Math.PI * R, CancellationToken.None);
        var reads = _store.PointReads;
        var second = await service.GetAsync(Session, 2 * Math.PI * R, CancellationToken.None);

        Assert.NotNull(first.Ideal);
        Assert.Null(first.Reason);
        Assert.Equal(PerformanceSource.Estimated, first.Ideal!.Summary.Performance);
        Assert.Same(first.Ideal, second.Ideal);
        Assert.Equal(reads, _store.PointReads);
    }

    [Fact]
    public async Task New_edges_give_a_new_ideal_line()
    {
        // Final review: the cache key (point count, length) did not change when a corridor was rebuilt.
        _track.Data = new TrackData(Ring(), null, false);
        var service = Service();
        var first = await service.GetAsync(Session, 2 * Math.PI * R, CancellationToken.None);

        _track.Data = new TrackData(Ring(width: 9), null, false);
        var second = await service.GetAsync(Session, 2 * Math.PI * R, CancellationToken.None);

        Assert.NotSame(first.Ideal, second.Ideal);
        // On a plain ring the line sits on the outside: a wider ring means a larger radius (a different lap time).
        Assert.NotEqual(first.Ideal!.Lap.LapTimeSeconds, second.Ideal!.Lap.LapTimeSeconds, 3);
    }

    [Fact]
    public async Task A_track_that_is_not_a_loop_is_logged()
    {
        var open = new TrackGeometry([.. Enumerable.Range(0, 300).Select(i => new TrackPoint(i * 2f, i * 2f, 0))],
            [.. Enumerable.Range(0, 300).Select(i => new EdgePoint(i * 2f, -5))], [.. Enumerable.Range(0, 300).Select(i => new EdgePoint(i * 2f, 5))],
            600, TrackGeometrySource.Laps);
        _track.Data = new TrackData(open, null, false);

        var result = await Service().GetAsync(Session, 600, CancellationToken.None);

        Assert.Equal(IdealUnavailable.NotALoop, result.Reason);
        Assert.Contains(_log.Entries, e => e.Message.Contains("NotALoop"));
    }

    [Fact]
    public async Task No_edges_give_no_ideal_line()
    {
        _track.Data = TrackData.None;

        var result = await Service().GetAsync(Session, 1000, CancellationToken.None);

        Assert.Null(result.Ideal);
        Assert.Equal(IdealUnavailable.NoEdges, result.Reason);
    }

    [Fact]
    public async Task A_failure_is_logged_not_thrown()
    {
        _track.Data = new TrackData(Ring(), null, false);
        _store.FailSessionReads = true;

        var result = await Service().GetAsync(Session, 2 * Math.PI * R, CancellationToken.None);

        Assert.Equal(IdealUnavailable.Failed, result.Reason);
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warning);
    }
}
