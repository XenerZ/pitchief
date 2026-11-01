namespace PitChief.Telemetry.Laps;

/// <summary>One raw telemetry sample of a lap in progress.</summary>
public readonly record struct LapSample(
    double Distance,
    double LapTime,
    double? SpeedMs,
    double? Throttle,
    double? Brake,
    int? Gear,
    double? Steering,
    double? X,
    double? Z,
    bool InPit);
