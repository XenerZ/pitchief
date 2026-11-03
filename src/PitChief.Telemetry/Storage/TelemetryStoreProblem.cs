namespace PitChief.Telemetry.Storage;

/// <summary>Typed state of the telemetry store for the UI (the raw detail goes only to the log).</summary>
public enum TelemetryStoreProblem
{
    /// <summary>Healthy, or not opened yet.</summary>
    None,

    /// <summary>An unreadable database file was moved aside and a new one created: older sessions are gone from the list.</summary>
    Recovered,

    /// <summary>The last write failed (e.g. disk full, read-only file); reads may still work.</summary>
    WriteFailed,

    /// <summary>The database cannot be used (locked, newer schema, cannot open); nothing is saved this run.</summary>
    Unavailable,

    /// <summary>Upgrading an older database failed; the file is left as it was and nothing is saved until restart.</summary>
    MigrationFailed,
}
