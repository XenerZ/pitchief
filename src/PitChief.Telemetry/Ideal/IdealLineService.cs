using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;

namespace PitChief.Telemetry.Ideal;

/// <summary>The ideal lap, or why there is none.</summary>
public sealed record IdealResult(IdealLap? Ideal, IdealUnavailable? Reason);

public interface IIdealLineService
{
    Task<IdealResult> GetAsync(StoredSession session, double trackLength, CancellationToken ct);
}

/// <summary>
/// The ideal line of a session's track for its car (spec S3c): the track's edges from <see cref="ITrackDataService"/>,
/// the car's limits from the player's laps of that car on any track (up to <see cref="SessionCap"/> recent sessions ×
/// <see cref="LapCap"/> fastest, not partial, not pit), then line, speed and lap. Kept in memory by track, car, edges,
/// the number of laps behind the limits and the lap length; any failure is logged and reported as
/// <see cref="IdealUnavailable.Failed"/>.
/// </summary>
public sealed class IdealLineService(ITrackDataService track, ITelemetryStore store, ILogger<IdealLineService> logger) : IIdealLineService
{
    public const int SessionCap = 10;
    public const int LapCap = 20;

    private readonly ConcurrentDictionary<string, IdealResult> _built = new();
    private const int BuiltCap = 16;

    /// <summary>
    /// A cheap summary of the track's shape (the line's position and the width between the edges at every ~64th point):
    /// a rebuilt corridor of the same size but another shape gives another key.
    /// </summary>
    private static double Fingerprint(TrackGeometry g)
    {
        var sum = 0.0;
        var step = Math.Max(1, g.Line.Count / 64);
        for (var i = 0; i < g.Line.Count; i += step)
        {
            var (p, l, r) = (g.Line[i], g.Left[i], g.Right[i]);
            if (float.IsFinite(p.X) && float.IsFinite(p.Z)) sum += Math.Abs(p.X) + Math.Abs(p.Z);
            if (float.IsFinite(l.X) && float.IsFinite(r.X)) sum += (l.X - r.X) * (double)(l.X - r.X) + (l.Z - r.Z) * (double)(l.Z - r.Z);
        }
        return sum;
    }

    public async Task<IdealResult> GetAsync(StoredSession session, double trackLength, CancellationToken ct)
    {
        try
        {
            var data = await track.GetAsync(session, trackLength, ct).ConfigureAwait(false);
            if (data.Edges is not { } edges) return new IdealResult(null, IdealUnavailable.NoEdges);

            var sessions = (await store.GetSessionsAsync(ct).ConfigureAwait(false))
                .Where(s => s.Game == session.Game && s.Car == session.Car)
                .OrderByDescending(s => s.LastLapAt).Take(SessionCap).ToList();
            var laps = new List<StoredLap>();
            foreach (var s in sessions)
                laps.AddRange((await store.GetLapsAsync(s.Id, ct).ConfigureAwait(false))
                    .Where(l => !l.Partial && !l.Pit).OrderBy(l => l.LapTimeSeconds).Take(LapCap));

            var newest = laps.Count == 0 ? 0 : laps.Max(l => l.Id);
            var key = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{session.Game}|{session.Track}|{session.Car}|{edges.Source}|{edges.Line.Count}|{edges.Length:0.0}|{Fingerprint(edges):0.000}|{laps.Count}|{newest}|{trackLength:0.0}");
            if (_built.TryGetValue(key, out var cached)) return cached;

            var points = new List<IReadOnlyList<LapPoint>>(laps.Count);
            foreach (var lap in laps) points.Add(await store.GetPointsAsync(lap.Id, ct).ConfigureAwait(false));
            var car = CarPerformanceBuilder.Build(points);

            IdealResult result;
            if (MinCurvatureLine.Solve(edges, out var reason) is { } path)
            {
                var speed = SpeedProfile.Compute(path, car);
                result = new IdealResult(IdealLapBuilder.Build(path, speed, car, trackLength, session.Car), null);
            }
            else
            {
                logger.LogInformation("No ideal line for {Game} {Track}: {Reason}", session.Game, session.Track, reason);
                result = new IdealResult(null, reason ?? IdealUnavailable.Failed);
            }

            if (_built.Count >= BuiltCap) _built.Clear();
            _built[key] = result;
            return result;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "No ideal line for {Game} {Track} {Car}", session.Game, session.Track, session.Car);
            return new IdealResult(null, IdealUnavailable.Failed);
        }
    }
}
