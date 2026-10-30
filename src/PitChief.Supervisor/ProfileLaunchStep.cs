using System.Text.Json.Nodes;
using PitChief.Core;
using PitChief.Settings;

namespace PitChief.Supervisor;

/// <summary>
/// Makes the requested profile start CrewChief straight into its run loop, minimized to the tray.
/// Only these keys are written; everything else the user set stays as is.
/// </summary>
public sealed class ProfileLaunchStep(ProfileStore store) : IPreLaunchStep
{
    private static readonly IReadOnlyDictionary<string, JsonNode?> LaunchKeys = new Dictionary<string, JsonNode?>
    {
        ["run_immediately"] = JsonValue.Create(true),
        ["minimize_on_startup"] = JsonValue.Create(true),
        ["minimize_to_tray"] = JsonValue.Create(true),
    };

    public int Order => 0;

    public Task RunAsync(LaunchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        store.ApplyOverrides(request.ProfileName, LaunchKeys);
        return Task.CompletedTask;
    }
}
