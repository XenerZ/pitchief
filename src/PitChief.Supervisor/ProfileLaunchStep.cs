using System.Text.Json.Nodes;
using PitChief.Core;
using PitChief.Settings;

namespace PitChief.Supervisor;

/// <summary>
/// Makes the requested profile start CrewChief straight into its run loop. Only these keys are written; everything
/// else the user set stays as is.
/// </summary>
/// <remarks>
/// Minimizing is turned off: CrewChief's <c>minimize_on_startup</c>/<c>minimize_to_tray</c> do not hide its window
/// (M0/E4), and minimizing before the window handle exists is a likely trigger of the "Fatal error during start up"
/// race (M0/E9). <see cref="CrewChiefSupervisor"/> hides the window itself after launch.
/// </remarks>
public sealed class ProfileLaunchStep(ProfileStore store) : IPreLaunchStep
{
    private static readonly IReadOnlyDictionary<string, JsonNode?> LaunchKeys = new Dictionary<string, JsonNode?>
    {
        ["run_immediately"] = JsonValue.Create(true),
        ["minimize_on_startup"] = JsonValue.Create(false),
        ["minimize_to_tray"] = JsonValue.Create(false),
    };

    /// <summary>Profile keys this step overwrites on every start; the settings screen shows them read-only.</summary>
    public static IReadOnlyCollection<string> ManagedKeys => [.. LaunchKeys.Keys];

    public int Order => 0;

    public Task RunAsync(LaunchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        store.ApplyOverrides(request.ProfileName, LaunchKeys);
        return Task.CompletedTask;
    }
}
