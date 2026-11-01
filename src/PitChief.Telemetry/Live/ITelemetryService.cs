namespace PitChief.Telemetry.Live;

/// <summary>Live telemetry analysis: delta to the chosen reference and a summary after every finished lap.</summary>
public interface ITelemetryService
{
    LiveDelta Delta { get; }

    LapSummary? LastSummary { get; }

    ReferenceChoice Reference { get; }

    /// <summary>
    /// Raised on the service's own queue thread (subscribers marshal to their UI thread): at most ~10 times per second
    /// for delta updates, immediately for a new <see cref="LastSummary"/> or reference.
    /// </summary>
    event Action? Changed;

    /// <summary>Selects the reference for the current game/track/car (persisted outside replays); applies at once.</summary>
    Task SetReferenceAsync(ReferenceChoice choice, CancellationToken ct);

    Task StartAsync(CancellationToken ct);
}
