using System.Text.Json.Nodes;
using PitChief.Core;
using PitChief.Settings;

namespace PitChief.Bridge.Config;

/// <summary>
/// Before every CrewChief launch: points CrewChief's MQTT telemetry at PitChief's broker and turns on the profile
/// features PitChief reads (MQTT telemetry and shared memory). Runs after <c>ProfileLaunchStep</c> (Order 0).
/// </summary>
/// <remarks>
/// <c>update_interval</c> is 40 ms: M0/E2 measured 21-22 Hz at 40 ms but only 16 Hz at 50 ms (Windows timer
/// granularity). The broker port and driver topic name are read on every run, since the broker may restart on
/// another port.
/// </remarks>
public sealed class BridgeLaunchStep(
    MqttConfigWriter writer,
    ProfileStore profiles,
    Func<int> brokerPort,
    Func<string> driverTopicName) : IPreLaunchStep
{
    public const int UpdateIntervalMs = 40;

    public int Order => 10;

    public Task RunAsync(LaunchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        writer.Write(brokerPort());
        profiles.ApplyOverrides(request.ProfileName, new Dictionary<string, JsonNode?>
        {
            ["enable_mqtt_telemetry"] = JsonValue.Create(true),
            ["enable_shared_memory"] = JsonValue.Create(true),
            ["mqtt_topic_drivername"] = JsonValue.Create(driverTopicName()),
            ["update_interval"] = JsonValue.Create(UpdateIntervalMs),
        });
        return Task.CompletedTask;
    }
}
