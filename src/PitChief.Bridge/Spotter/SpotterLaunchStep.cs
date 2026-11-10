using System.Text.Json.Nodes;
using PitChief.Core;
using PitChief.Settings;
using PitChief.Settings.Controllers;

namespace PitChief.Bridge.Spotter;

/// <summary>
/// Before every CrewChief launch: CrewChief is only the spotter now, so its shared memory (radio log, heartbeat) is on
/// and its MQTT telemetry is off (PitChief reads SimHub). The launched game is added to <c>limit_available_games</c>
/// when the profile limits games without it, or CrewChief refuses the <c>-game</c> argument (step 0: LMU on an
/// AC-only profile). CrewChief's "replay the last message" button gets a keyboard key for the Start page's radio test
/// (<see cref="RadioTestBinding"/>) while CrewChief is still stopped (it rewrites ControllerData itself). Runs after
/// <c>ProfileLaunchStep</c> (Order 0). With <paramref name="settings"/>, CrewChief's own voice follows
/// <see cref="AppSettings.CrewChiefVoice"/>: off sets <c>messages_volume</c> to 0 and remembers the volume it had, on puts
/// that volume back once (PitChief's own spotter speaks instead).
/// </summary>
public sealed class SpotterLaunchStep(ProfileStore profiles, ControllerDataStore? controllers = null, AppSettingsStore? settings = null) : IPreLaunchStep
{
    public const string VolumeKey = "messages_volume";

    /// <summary>Remembered when the profile had no volume of its own: restoring then removes the key again.</summary>
    public const double NoVolume = -1;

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

        var restore = CrewChiefVoice(request.ProfileName, overrides);
        profiles.ApplyOverrides(request.ProfileName, overrides);
        if (restore is { } before)
        {
            if (before == NoVolume) RemoveVolume(request.ProfileName);
            Forget(request.ProfileName); // only once the profile has its volume back
        }

        BindRadioTest(request.ProfileName);
        return Task.CompletedTask;
    }

    // Adds the volume override. Muting remembers this profile's volume (once); returns the remembered volume to forget
    // after the profile was written when it is being restored (NoVolume: remove the key again).
    private double? CrewChiefVoice(string profile, Dictionary<string, JsonNode?> overrides)
    {
        if (settings is null) return null;
        var app = settings.Load();
        var remembered = app.CrewChiefVolumesBeforeMute;
        if (!app.CrewChiefVoice)
        {
            var current = profiles.Read(profile)["userSettings"]?[VolumeKey];
            var volume = current is null ? NoVolume : current.GetValue<double>();
            if (volume != 0 && !remembered.ContainsKey(profile))
                settings.Save(app with { CrewChiefVolumesBeforeMute = new Dictionary<string, double>(remembered) { [profile] = volume } });
            overrides[VolumeKey] = JsonValue.Create(0.0);
            return null;
        }

        if (!remembered.TryGetValue(profile, out var before)) return null;
        if (before != NoVolume) overrides[VolumeKey] = JsonValue.Create(before);
        return before;
    }

    private void Forget(string profile)
    {
        var app = settings!.Load();
        settings.Save(app with { CrewChiefVolumesBeforeMute = app.CrewChiefVolumesBeforeMute.Where(p => p.Key != profile).ToDictionary() });
    }

    private void RemoveVolume(string profile)
    {
        var json = profiles.Read(profile);
        if (json["userSettings"] is JsonObject user && user.Remove(VolumeKey)) profiles.Write(profile, json);
    }

    // Only an existing file: CrewChief writes the full one the first time it runs a profile. A broken file is left alone.
    private void BindRadioTest(string profile)
    {
        if (controllers is null || !controllers.Exists(profile)) return;
        try
        {
            var file = controllers.Read(profile);
            var bound = RadioTestBinding.EnsureBound(file);
            if (!ReferenceEquals(bound, file)) controllers.Write(profile, bound);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ProfileCorruptException or System.Text.Json.JsonException)
        {
            // The radio test then says the button is not bound; the launch goes on.
        }
    }
}
