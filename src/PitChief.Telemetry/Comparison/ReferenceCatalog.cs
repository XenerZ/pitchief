using PitChief.Core.Race;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;

namespace PitChief.Telemetry.Comparison;

/// <summary>The tabs of the reference (B) picker on the Telemetry page.</summary>
public enum ReferenceTab
{
    Mine,
    Rivals,
    Fastest,
}

/// <summary>A lap that can become B; <see cref="PlayerLap"/> or <see cref="FieldLap"/> holds its record.</summary>
/// <param name="SameCar">The car matches A's (<see cref="CarNames.Same"/>); false when no rival's did and every rival is offered.</param>
public sealed record ReferenceOption(
    ReferenceTab Tab,
    ComparableSource Source,
    long SourceId,
    string DriverName,
    string Car,
    int Number,
    double LapTimeSeconds,
    bool SameCar,
    bool HasPath)
{
    public StoredLap? PlayerLap { get; init; }

    public TrackFieldLap? FieldLap { get; init; }
}

/// <param name="RivalLaps">Every offered lap of each rival (by name), fastest first.</param>
public sealed record ReferenceList(
    IReadOnlyList<ReferenceOption> Mine,
    IReadOnlyList<ReferenceOption> RivalBests,
    IReadOnlyDictionary<string, IReadOnlyList<ReferenceOption>> RivalLaps,
    ReferenceOption? Fastest)
{
    public static ReferenceList Empty { get; } = new([], [], new Dictionary<string, IReadOnlyList<ReferenceOption>>(), null);
}

/// <summary>What A can be compared with (spec §2.2) and the chosen lap in the comparable shape.</summary>
public interface IReferenceCatalog
{
    Task<ReferenceList> ListAsync(StoredLap a, StoredSession session, CancellationToken ct);

    /// <summary>The lap on the grid; null when it has no points, or a rival's lap covers too little of the grid.</summary>
    Task<ComparableLap?> LoadAsync(ReferenceOption option, double trackLength, CancellationToken ct);
}

/// <summary>
/// Reference laps from the store. Mine: the player's laps of the track and car (A's session and the
/// <see cref="OtherSessionCap"/> most recent others, at most <see cref="OtherSessionLapCap"/> valid ones each), not pit,
/// not partial. Rivals: each rival's laps of the track (not partial, in or out laps), grouped by name, of A's car when any
/// rival drove it, else of every car. Fastest: the quickest of the player's record and the same-car rivals. Paths are
/// read only by <see cref="LoadAsync"/>.
/// </summary>
public sealed class ReferenceCatalog(ITelemetryStore store) : IReferenceCatalog
{
    public const int OtherSessionCap = 10;
    public const int OtherSessionLapCap = 20;

    public async Task<ReferenceList> ListAsync(StoredLap a, StoredSession session, CancellationToken ct)
    {
        var sessions = await store.GetSessionsAsync(ct).ConfigureAwait(false);
        var mine = new List<StoredLap>();
        var others = sessions
            .Where(s => s.Id != session.Id && s.Game == session.Game && s.Track == session.Track && s.Car == session.Car)
            .OrderByDescending(s => s.LastLapAt).Take(OtherSessionCap);
        foreach (var s in sessions.Where(s => s.Id == session.Id).Concat(others))
        {
            var laps = (await store.GetLapsAsync(s.Id, ct).ConfigureAwait(false)).Where(l => !l.Pit && !l.Partial && l.Id != a.Id);
            mine.AddRange(s.Id == session.Id ? laps : laps.Where(l => l.Valid).OrderBy(l => l.LapTimeSeconds).Take(OtherSessionLapCap));
        }
        if (await store.GetRecordAsync(session.Game, session.Track, session.Car, ct).ConfigureAwait(false) is { } record
            && record.Id != a.Id && mine.All(l => l.Id != record.Id))
            mine.Add(record);

        var mineOptions = mine.OrderBy(l => l.LapTimeSeconds).ThenBy(l => l.Id)
            .Select(l => new ReferenceOption(ReferenceTab.Mine, ComparableSource.PlayerLap, l.Id, session.Driver, session.Car, l.Number,
                l.LapTimeSeconds, true, true) { PlayerLap = l })
            .ToList();

        var field = (await store.GetTrackFieldLapsAsync(session.Game, session.Track, ct).ConfigureAwait(false))
            .Where(f => f.Lap.LapTimeSeconds is > 0 && (f.Lap.Flags & (FieldLapFlags.Partial | FieldLapFlags.InLap | FieldLapFlags.OutLap)) == 0)
            .ToList();
        var sameCar = field.Where(f => CarNames.Same(f.Driver.Car, session.Car)).ToList();
        var offered = sameCar.Count > 0 ? sameCar : field;
        var matches = sameCar.Count > 0;

        var rivalLaps = offered
            .GroupBy(f => f.Driver.Name)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ReferenceOption>)g.OrderBy(f => f.Lap.Valid == false).ThenBy(f => f.Lap.LapTimeSeconds).ThenBy(f => f.Lap.Id)
                    .Select(f => new ReferenceOption(ReferenceTab.Rivals, ComparableSource.FieldLap, f.Lap.Id, f.Driver.Name,
                        f.Driver.Car ?? "", f.Lap.Number, f.Lap.LapTimeSeconds!.Value, matches, true) { FieldLap = f })
                    .ToList());
        var rivalBests = rivalLaps.Values.Select(l => l[0]).OrderBy(Invalid).ThenBy(o => o.LapTimeSeconds).ThenBy(o => o.SourceId).ToList();

        // The store's best-lap rule: a valid lap beats any invalid one, then the fastest.
        // Only a lap faster than A is "the fastest": when A is it, there is nothing to show.
        var fastest = mineOptions.Concat(matches ? rivalBests : []).OrderBy(Invalid).ThenBy(o => o.LapTimeSeconds).FirstOrDefault();
        if (fastest is not null && fastest.LapTimeSeconds >= a.LapTimeSeconds) fastest = null;

        return new ReferenceList(mineOptions, rivalBests, rivalLaps, fastest is null ? null : fastest with { Tab = ReferenceTab.Fastest });
    }

    private static bool Invalid(ReferenceOption o) => o.PlayerLap is { Valid: false } || o.FieldLap?.Lap.Valid == false;

    public async Task<ComparableLap?> LoadAsync(ReferenceOption option, double trackLength, CancellationToken ct)
    {
        if (option.PlayerLap is { } lap)
        {
            var points = await store.GetPointsAsync(lap.Id, ct).ConfigureAwait(false);
            return points.Count < 2 ? null : new ComparableLap(ComparableSource.PlayerLap, lap.Id, lap.SessionId, option.DriverName,
                option.Car, null, lap.Number, lap.LapTimeSeconds, lap.Sectors, lap.Valid, points);
        }

        if (option.FieldLap is not { } f || trackLength <= 0) return null;
        var path = await store.GetFieldPathAsync(f.Lap.Id, ct).ConfigureAwait(false);
        if (path.Count < 2) return null;
        var resampled = FieldLapResampler.Resample(path, f.Lap.LapTimeSeconds!.Value, trackLength);
        var comparable = new ComparableLap(ComparableSource.FieldLap, f.Lap.Id, f.Driver.SessionId, f.Driver.Name, f.Driver.Car ?? "",
            f.Driver.CarClass, f.Lap.Number, f.Lap.LapTimeSeconds.Value, f.Lap.Sectors, f.Lap.Valid ?? true, resampled);
        return comparable.Coverage >= TelemetryService.AnalysisCoverage ? comparable : null;
    }
}
