namespace PitChief.Telemetry.Laps;

/// <summary>One of the 500 resampled points of a lap; a channel without data is <see cref="float.NaN"/>.</summary>
public readonly record struct LapPoint(
    float Distance,
    float Time,
    float SpeedKmh,
    float Throttle,
    float Brake,
    float Gear,
    float Steering,
    float X,
    float Z);
