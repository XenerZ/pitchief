using PitChief.Core;
using PitChief.Supervisor;

namespace PitChief.Tests.Fakes;

/// <summary>In-memory <see cref="ICrewChiefSupervisor"/> with a settable status that records the calls made to it.</summary>
public sealed class FakeCrewChiefSupervisor : ICrewChiefSupervisor
{
    public SupervisorStatus Status { get; set; } = new(SupervisorState.Stopped, null, null, []);

    /// <summary>Call names in order ("Start", "Stop", ...); tests may append their own markers to check ordering.</summary>
    public List<string> Calls { get; } = [];

    public List<LaunchRequest> StartRequests { get; } = [];

    public event Action<SupervisorStatus>? StatusChanged;

    /// <summary>Sets <see cref="Status"/> and raises <see cref="StatusChanged"/> on the calling thread.</summary>
    public void Raise(SupervisorStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(status);
    }

    public Task InitializeAsync(CancellationToken ct)
    {
        Calls.Add("Initialize");
        return Task.CompletedTask;
    }

    public Task StartAsync(LaunchRequest request, CancellationToken ct)
    {
        Calls.Add("Start");
        StartRequests.Add(request);
        return Task.CompletedTask;
    }

    /// <summary>When set, <see cref="StopAsync"/> completes only with this task (to catch a caller mid-operation).</summary>
    public Task? StopGate { get; set; }

    public Task StopAsync(CancellationToken ct)
    {
        Calls.Add("Stop");
        return StopGate ?? Task.CompletedTask;
    }

    public Task RestartAsync(CancellationToken ct)
    {
        Calls.Add("Restart");
        return Task.CompletedTask;
    }

    public Task TakeOverAsync(LaunchRequest request, CancellationToken ct)
    {
        Calls.Add("TakeOver");
        return Task.CompletedTask;
    }

    public Task ShowCrewChiefWindowAsync()
    {
        Calls.Add("ShowWindow");
        return Task.CompletedTask;
    }
}
