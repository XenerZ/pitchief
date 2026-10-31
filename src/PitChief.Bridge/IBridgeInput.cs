using PitChief.Bridge.Mqtt;
using PitChief.Bridge.SharedMemory;

namespace PitChief.Bridge;

/// <summary>
/// Entry points that feed the bridge. Both only enqueue (cheap, thread-safe, never throw); processing happens on the
/// bridge's single consumer. Used by the broker callback, the shared-memory poll and the recording replayer.
/// </summary>
public interface IBridgeInput
{
    void OnMqtt(MqttInbound inbound);

    /// <summary>Feeds one shared-memory read; <see langword="null"/> means CrewChief's region is unavailable.</summary>
    void OnSharedMemory(CrewChiefSharedSnapshot? snapshot);
}
