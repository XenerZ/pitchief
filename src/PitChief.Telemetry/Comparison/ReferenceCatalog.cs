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

    /// <summary>The optimal lap stitched from the best mini-sectors (S3b).</summary>
    Optimal,

    /// <summary>The AI line: the median of the rivals' best laps (S3b).</summary>
    AiLine,

    /// <summary>The ideal line computed from the track (S3c); built by the ideal line service, not the catalog.</summary>
    Ideal,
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

    /// <summary>The laps an optimal lap or an AI line is built from (loaded by <see cref="IReferenceCatalog.LoadAsync"/>).</summary>
    public IReadOnlyList<ReferenceOption> Parts { get; init; } = [];
}

/// <param name="RivalLaps">Every offered lap of each rival (by name), fastest first.</param>
/// <param name="Optimal">Offered with at least <see cref="OptimalLapBuilder.MinLaps"/> candidate laps; its time is NaN until loaded.</param>
/// <param name="AiLine">Offered with at least <see cref="Track.TrackModelBuilder.MinDriversForAi"/> rivals of A's car; time NaN until loaded.</param>
public sealed record ReferenceList(
    IReadOnlyList<ReferenceOption> Mine,
    IReadOnlyList<ReferenceOption> RivalBests,
    IReadOnlyDictionary<string, IReadOnlyList<ReferenceOption>> RivalLaps,
    ReferenceOption? Fastest,
    ReferenceOption? Optimal = null,
    ReferenceOption? AiLine = null)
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

    /// <summary>Most laps of one rival that go into the optimal lap.</summary>
    public const int OptimalRivalLaps = 5;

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

        // Optimal: A, the player's other valid laps and the same-car rivals' best laps (up to OptimalRivalLaps each).
        var aOption = new ReferenceOption(ReferenceTab.Mine, ComparableSource.PlayerLap, a.Id, session.Driver, session.Car, a.Number,
            a.LapTimeSeconds, true, true) { PlayerLap = a };
        var parts = new[] { aOption }.Where(_ => a.Valid && !a.Partial && !a.Pit)
            .Concat(mineOptions.Where(o => o.PlayerLap is { Valid: true }))
            .Concat(matches ? rivalLaps.Values.SelectMany(l => l.Where(o => o.FieldLap?.Lap.Valid != false).Take(OptimalRivalLaps)) : [])
            .ToList();
        var optimal = parts.Count >= OptimalLapBuilder.MinLaps
            ? new ReferenceOption(ReferenceTab.Optimal, ComparableSource.Optimal, 0, "Optimal", session.Car, 0, double.NaN, true, true) { Parts = parts }
            : null;
        var aiLine = matches && rivalBests.Count >= Track.TrackModelBuilder.MinDriversForAi
            ? new ReferenceOption(ReferenceTab.AiLine, ComparableSource.AiLine, 0, "AI", session.Car, 0, double.NaN, true, true) { Parts = rivalBests }
            : null;

        return new ReferenceList(mineOptions, rivalBests, rivalLaps, fastest is null ? null : fastest with { Tab = ReferenceTab.Fastest },
            optimal, aiLine);
    }

    private static bool Invalid(ReferenceOption o) => o.PlayerLap is { Valid: false } || o.FieldLap?.Lap.Valid == false;

    /// <summary>Built optimal laps and AI lines by their parts: a tab clicked again does not reload every part lap.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, ComparableLap?> _built = new();
    private const int BuiltCap = 16;

    public async Task<ComparableLap?> LoadAsync(ReferenceOption option, double trackLength, CancellationToken ct)
    {
        if (option.Source is ComparableSource.Optimal or ComparableSource.AiLine)
        {
            var key = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{option.Source}|{trackLength:0.0}|{string.Join(',', option.Parts.Select(p => $"{p.Source}:{p.SourceId}"))}");
            if (_built.TryGetValue(key, out var cached)) return cached;
            var built = await BuildAsync(option, trackLength, ct).ConfigureAwait(false);
            if (_built.Count >= BuiltCap) _built.Clear();
            _built[key] = built;
            return built;
        }

        return await LoadOneAsync(option, trackLength, ct).ConfigureAwait(false);
    }

    private async Task<ComparableLap?> BuildAsync(ReferenceOption option, double trackLength, CancellationToken ct)
    {
        {
            var loaded = new List<ComparableLap>(option.Parts.Count);
            foreach (var part in option.Parts)
                if (await LoadAsync(part, trackLength, ct).ConfigureAwait(false) is { } partLap) loaded.Add(partLap);
            if (option.Source == ComparableSource.AiLine) return Track.TrackModelBuilder.AiReference(loaded, trackLength);
            return OptimalLapBuilder.Build(loaded, trackLength) is { } optimal ? optimal.Lap with { SectorSources = optimal.Sources } : null;
        }
    }

    private async Task<ComparableLap?> LoadOneAsync(ReferenceOption option, double trackLength, CancellationToken ct)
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
