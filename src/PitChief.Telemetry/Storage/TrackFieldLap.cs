namespace PitChief.Telemetry.Storage;

/// <summary>A rival lap of a track with its driver and when its session started (see <see cref="ITelemetryStore.GetTrackFieldLapsAsync"/>).</summary>
public sealed record TrackFieldLap(StoredDriver Driver, StoredFieldLap Lap, DateTimeOffset SessionStartedAt);
