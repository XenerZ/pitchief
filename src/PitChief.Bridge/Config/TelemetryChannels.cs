namespace PitChief.Bridge.Config;

/// <summary>
/// One entry of the <c>Channels</c> list in CrewChief's <c>mqtt_telemetry.json</c>.
/// </summary>
/// <param name="CrewChiefField">Member path inside CrewChief's <c>GameStateData</c> (C# member names, not class names).</param>
/// <param name="TelemetryField">Name of the field in the MQTT payload's <c>telemetry</c> object; the contract for the parser.</param>
public sealed record TelemetryChannel(string CrewChiefField, string TelemetryField);

/// <summary>
/// The channels PitChief asks CrewChief to publish. Every <see cref="TelemetryChannel.CrewChiefField"/> is a real
/// <c>GameStateData</c> member path (checked against CrewChief's <c>GameStateData.cs</c> / <c>CarData.cs</c>).
/// </summary>
/// <remarks>
/// There is no <c>OpponentData</c> channel in v1 (M0/E1: the dictionary held a single entry and the payload grows
/// by ~18 KB). There is also no direct "laps remaining" field in CrewChief; the parser derives it from
/// <c>SessionNumberOfLaps</c> and <c>CompletedLaps</c>.
/// </remarks>
public static class TelemetryChannels
{
    public static IReadOnlyList<TelemetryChannel> All { get; } =
    [
        // The default channels of the mqtt_telemetry.json shipped with CrewChief.
        new("ControlData.ClutchPedal", "Clutch"),
        new("ControlData.BrakePedal", "Brake"),
        new("ControlData.ThrottlePedal", "Throttle"),
        new("ControlData.HandBrake", "Handbrake"),
        new("ControlData.SteeringWheelAngle", "SteeringAngle"),
        new("EngineData.EngineRpm", "Rpms"),
        new("TransmissionData.Gear", "Gear"),
        new("PositionAndMotionData.CarSpeed", "SpeedMs"),
        new("PositionAndMotionData.DistanceRoundTrack", "DistanceRoundTrack"),
        new("PositionAndMotionData.WorldPosition[0]", "WorldPosition_x"),
        new("PositionAndMotionData.WorldPosition[1]", "WorldPosition_y"),
        new("PositionAndMotionData.WorldPosition[2]", "WorldPosition_z"),
        new("SessionData.LapCount", "CurrentLap"),
        new("SessionData.LapTimeCurrent", "CurrentLapTime"),
        new("SessionData.LapTimePrevious", "LapTimePrevious"),
        new("SessionData.CurrentLapIsValid", "CurrentLapIsValid"),
        new("SessionData.PreviousLapWasValid", "PreviousLapWasValid"),
        new("carClass.carClassEnumString", "CarClass"),

        // Added by PitChief.
        new("FuelData.FuelLeft", "FuelLeft"),
        new("FuelData.FuelCapacity", "FuelCapacity"),
        new("PitData.InPitlane", "InPitlane"),
        new("SessionData.ClassPosition", "Position"),
        new("SessionData.TimeDeltaFront", "GapAhead"),
        new("SessionData.TimeDeltaBehind", "GapBehind"),
        new("SessionData.SessionType", "SessionType"),
        new("SessionData.SessionPhase", "SessionPhase"),
        new("SessionData.SessionTimeRemaining", "SessionTimeRemaining"),
        new("SessionData.SessionNumberOfLaps", "SessionNumberOfLaps"),
        new("SessionData.CompletedLaps", "CompletedLaps"),
        new("SessionData.PlayerLapTimeSessionBest", "LapTimeBest"),
        new("SessionData.Flag", "Flag"),
    ];
}
