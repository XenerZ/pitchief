namespace PitChief.Core;

/// <summary>
/// Work done before every CrewChief launch (including watchdog restarts), e.g. preparing the profile or the
/// MQTT configuration. Steps run in ascending <see cref="Order"/>; a step that throws aborts the launch.
/// </summary>
public interface IPreLaunchStep
{
    int Order { get; }

    Task RunAsync(LaunchRequest request, CancellationToken ct);
}
