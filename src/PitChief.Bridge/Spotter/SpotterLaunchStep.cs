using System.Text.Json.Nodes;
using PitChief.Core;
using PitChief.Settings;

namespace PitChief.Bridge.Spotter;

/// <summary>
/// Before every CrewChief launch: CrewChief is only the spotter now, so its shared memory (radio log, heartbeat) is on
/// and its MQTT telemetry is off (PitChief reads SimHub). The launched game is added to <c>limit_available_games</c>
/// when the profile limits games without it, or CrewChief refuses the <c>-game</c> argument (step 0: LMU on an
/// AC-only profile). Runs after <c>ProfileLaunchStep</c> (Order 0).
/// </summary>
public sealed class SpotterLaunchStep(ProfileStore profiles) : IPreLaunchStep
{
    /// <summary>Profile keys this step overwrites on every start; the settings screen shows them read-only.</summary>
    public static IReadOnlyCollection<string> ManagedKeys { get; } = ["enable_shared_memory", "enable_mqtt_telemetry"];

    public int Order => 10;

    public Task RunAsync(LaunchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var overrides = new Dictionary<string, JsonNode?>
        {
            ["enable_shared_memory"] = JsonValue.Create(true),
            ["enable_mqtt_telemetry"] = JsonValue.Create(false),
        };

        var limit = (string?)profiles.Read(request.ProfileName)["userSettings"]?["limit_available_games"];
        var games = (limit ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (games.Length > 0 && !games.Contains(request.GameId, StringComparer.OrdinalIgnoreCase))
            overrides["limit_available_games"] = JsonValue.Create(string.Join(",", [.. games, request.GameId]));

        profiles.ApplyOverrides(request.ProfileName, overrides);
        return Task.CompletedTask;
    }
}
