namespace PitChief.Bridge.Mqtt;

/// <summary>An application message published to the embedded broker by a client.</summary>
/// <param name="Topic">MQTT topic the client published to.</param>
/// <param name="Payload">Payload copy that outlives the broker callback.</param>
/// <param name="ReceivedAt">Broker-side receive time (from <see cref="PitChief.Core.IClock"/>).</param>
public sealed record MqttInbound(string Topic, ReadOnlyMemory<byte> Payload, DateTimeOffset ReceivedAt);
