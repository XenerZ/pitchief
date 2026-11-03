using PitChief.Core.Race;

namespace PitChief.Tests.Fakes;

/// <summary>A SimHub source the test drives: raise responses by hand, set state and rate.</summary>
public sealed class FakeSimDataSource : ISimDataSource
{
    public SimSourceState State { get; set; } = SimSourceState.Unavailable;

    public double? UpdateHz { get; set; }

    public TimeSpan? LastLatency { get; set; }

    public bool Started { get; private set; }

    /// <summary>Thrown by <see cref="StartAsync"/> when set.</summary>
    public Exception? StartFailure { get; set; }

    public event Action<SimSnapshot>? Snapshot;

    public event Action? StateChanged;

    public event Action<string, string?, DateTimeOffset>? RawResponse;

    public Task StartAsync(CancellationToken ct)
    {
        if (StartFailure is { } failure) throw failure;
        ct.ThrowIfCancellationRequested();
        Started = true;
        return Task.CompletedTask;
    }

    public void Raise(string gameData, string? leaderboard, DateTimeOffset at) => RawResponse?.Invoke(gameData, leaderboard, at);

    public void RaiseSnapshot(SimSnapshot snapshot) => Snapshot?.Invoke(snapshot);

    public void SetState(SimSourceState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
