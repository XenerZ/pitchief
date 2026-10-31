using PitChief.Bridge.SharedMemory;
using PitChief.Core;

namespace PitChief.Bridge.Diagnostics;

/// <summary>
/// Detects "CrewChief is connected to a game but sends no telemetry" (wrong plugin, MQTT disabled in the profile,
/// wrong broker port).
/// </summary>
/// <remarks>
/// The warning is on while CrewChief runs, its shared memory has shown <c>UpdateStatus == 2</c> continuously for more
/// than <see cref="Threshold"/>, and not a single MQTT message arrived since CrewChief started (the message total
/// taken when <c>crewChiefRunning</c> turned true is the baseline). M0/E5: status 2 stays after the game closes, so
/// "no MQTT in the last 15 s" would warn after every session; one message since start is proof enough that the
/// telemetry path works. The warning clears as soon as a message arrives, CrewChief stops or the status leaves 2.
/// Not thread-safe: called from one poll.
/// </remarks>
public sealed class TelemetryWatch(IClock clock)
{
    /// <summary>How long status 2 without any MQTT message is tolerated.</summary>
    public static readonly TimeSpan Threshold = TimeSpan.FromSeconds(15);

    private const int UpdatingStatus = BridgeHeartbeat.UpdatingStatus;

    private bool _running;
    private long _baseline;
    private DateTimeOffset? _updatingSince;

    public bool NoTelemetryWarning { get; private set; }

    /// <param name="crewChiefRunning">The supervisor reports CrewChief as running.</param>
    /// <param name="shm">Latest shared-memory read; null while the region is unavailable.</param>
    /// <param name="mqttMessagesTotal">All MQTT messages received so far (<see cref="BridgeStats.MqttMessagesTotal"/>).</param>
    public void Update(bool crewChiefRunning, CrewChiefSharedSnapshot? shm, long mqttMessagesTotal)
    {
        if (!crewChiefRunning)
        {
            _running = false;
            _updatingSince = null;
            NoTelemetryWarning = false;
            return;
        }

        if (!_running)
        {
            _running = true;
            _baseline = mqttMessagesTotal;
            _updatingSince = null;
        }

        if (shm?.UpdateStatus != UpdatingStatus)
        {
            _updatingSince = null;
            NoTelemetryWarning = false;
            return;
        }

        var now = clock.UtcNow;
        _updatingSince ??= now;
        NoTelemetryWarning = mqttMessagesTotal <= _baseline && now - _updatingSince.Value > Threshold;
    }
}
