using PitChief.Telemetry.Analysis;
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
    Task<ReferenceChoice> GetReferenceAsync(string game, string track, string car, CancellationToken ct);
    Task SetReferenceAsync(string game, string track, string car, ReferenceChoice choice, CancellationToken ct);

    /// <summary>The store state the UI shows (localized); <see cref="TelemetryStoreProblem.None"/> when healthy.</summary>
    TelemetryStoreProblem Problem { get; }

    /// <summary>Raw detail of <see cref="Problem"/> for logs and diagnostics files, never for the UI; null when healthy.</summary>
    string? LastError { get; }
}
