using PitChief.Telemetry.Storage;

namespace PitChief.UI;

/// <summary>Localized telemetry-store state shared by the Telemetry page and Diagnostics (raw store text stays in the log).</summary>
public static class StoreFormat
{
    public static string StoreProblem(this Texts t, TelemetryStoreProblem problem) => problem switch
    {
        TelemetryStoreProblem.Recovered => t["TelemetryStoreRecovered"],
        TelemetryStoreProblem.WriteFailed => t["TelemetryStoreWriteFailed"],
        TelemetryStoreProblem.Unavailable => t["TelemetryStoreUnavailable"],
        TelemetryStoreProblem.MigrationFailed => t["TelemetryStoreMigrationFailed"],
        _ => t["TelemetryStoreOk"],
    };
}
