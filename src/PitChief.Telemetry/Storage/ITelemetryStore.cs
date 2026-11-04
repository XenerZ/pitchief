using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;

namespace PitChief.Telemetry.Storage;

public interface ITelemetryStore
{
    Task<long> SaveLapAsync(RecordedLap lap, CancellationToken ct);
    Task<IReadOnlyList<StoredSession>> GetSessionsAsync(CancellationToken ct);
    Task<IReadOnlyList<StoredLap>> GetLapsAsync(long sessionId, CancellationToken ct);
    Task<IReadOnlyList<LapPoint>> GetPointsAsync(long lapId, CancellationToken ct);

    /// <summary>One lap by id (without points); null when it does not exist (e.g. removed by retention).</summary>
    Task<StoredLap?> GetLapAsync(long lapId, CancellationToken ct);

    /// <summary>Fastest valid lap (not pit, not partial) for the game/track/car; falls back to the fastest such lap (Valid stays false).</summary>
    Task<StoredLap?> GetRecordAsync(string game, string track, string car, CancellationToken ct);

    /// <summary>Same selection rule as <see cref="GetRecordAsync"/>, limited to one session.</summary>
    Task<StoredLap?> GetSessionBestAsync(long sessionId, CancellationToken ct);

    Task<(double? Length, IReadOnlyList<Corner>? Corners)> GetTrackAsync(string game, string track, string car, CancellationToken ct);
    Task SaveTrackAsync(string game, string track, string car, double length, IReadOnlyList<Corner> corners, CancellationToken ct);

    /// <summary>The track corridor learned from laps (schema v4); null when none was saved or it cannot be read.</summary>
    Task<PitChief.Telemetry.Track.TrackModel?> GetTrackModelAsync(string game, string track, CancellationToken ct);

    Task SaveTrackModelAsync(string game, string track, PitChief.Telemetry.Track.TrackModel model, CancellationToken ct);
    Task<ReferenceChoice> GetReferenceAsync(string game, string track, string car, CancellationToken ct);
    Task SetReferenceAsync(string game, string track, string car, ReferenceChoice choice, CancellationToken ct);

    /// <summary>
    /// Saves rival laps in one transaction: each under the session its key resolves to (the same rule as the player's
    /// laps), its driver inserted or updated by <c>(session, driver key)</c>.
    /// </summary>
    Task SaveFieldLapsAsync(IReadOnlyList<FieldLap> laps, CancellationToken ct);

    Task<IReadOnlyList<StoredDriver>> GetDriversAsync(long sessionId, CancellationToken ct);
    Task<IReadOnlyList<StoredFieldLap>> GetFieldLapsAsync(long driverId, CancellationToken ct);

    /// <summary>
    /// Rival laps of every session of the track (timed, not partial, in or out laps), fastest first: at most
    /// <see cref="SqliteTelemetryStore.TrackFieldLapsPerDriver"/> per driver name and
    /// <see cref="SqliteTelemetryStore.TrackFieldLapCap"/> in all; without paths (<see cref="GetFieldPathAsync"/>).
    /// </summary>
    Task<IReadOnlyList<TrackFieldLap>> GetTrackFieldLapsAsync(string game, string track, CancellationToken ct);

    /// <summary>Empty when the lap does not exist or was stored without a path.</summary>
    Task<IReadOnlyList<FieldSample>> GetFieldPathAsync(long fieldLapId, CancellationToken ct);

    /// <summary>Deletes rival laps recorded more than <paramref name="age"/> ago and drivers left without laps; returns the number of laps deleted.</summary>
    Task<int> DeleteFieldDataOlderThanAsync(TimeSpan age, CancellationToken ct);

    /// <summary>The store state the UI shows (localized); <see cref="TelemetryStoreProblem.None"/> when healthy.</summary>
    TelemetryStoreProblem Problem { get; }

    /// <summary>Raw detail of <see cref="Problem"/> for logs and diagnostics files, never for the UI; null when healthy.</summary>
    string? LastError { get; }
}
