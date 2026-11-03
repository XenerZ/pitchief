namespace PitChief.Telemetry.Field;

/// <summary>The whole field live: standings with sectors, and every rival lap saved to the telemetry store.</summary>
public interface IFieldService : IAsyncDisposable
{
    /// <summary>The latest standings. Safe from any thread.</summary>
    StandingsView Current { get; }

    /// <summary>Raised (on the service's own thread) when <see cref="Current"/> changed; at most 4 times a second.</summary>
    event Action? Changed;

    Task StartAsync(CancellationToken ct);
}
