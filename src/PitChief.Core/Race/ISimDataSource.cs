namespace PitChief.Core.Race;

/// <summary>A source of live race data (SimHub today). Events are raised on the source's own thread.</summary>
public interface ISimDataSource : IAsyncDisposable
{
    SimSourceState State { get; }

    /// <summary>How often the data actually changes (detected), null until known.</summary>
    double? UpdateHz { get; }

    /// <summary>Round-trip time of the latest successful request.</summary>
    TimeSpan? LastLatency { get; }

    /// <summary>A snapshot with new data (repeats of the same packet are not raised).</summary>
    event Action<SimSnapshot>? Snapshot;

    event Action? StateChanged;

    /// <summary>
    /// The raw responses behind each new snapshot (game data, the field or null, when received), raised before
    /// <see cref="Snapshot"/>; the bridge parses and records these so a replay takes the same path as live data.
    /// </summary>
    event Action<string, string?, DateTimeOffset>? RawResponse;

    Task StartAsync(CancellationToken ct);
}
