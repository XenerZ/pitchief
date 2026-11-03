namespace PitChief.Core.Race;

/// <summary>Tyre readings in the order front-left, front-right, rear-left, rear-right.</summary>
public sealed record TyreReadings(double?[] Temperature, double?[] Pressure, double?[] Wear);

/// <summary>The player's car, one sample. Pedals are 0-1, distances metres, speeds m/s, times seconds.</summary>
public sealed record PlayerTelemetry
{
    public string? Name { get; init; }

    public string? CarModel { get; init; }

    public string? CarClass { get; init; }

    public double? Throttle { get; init; }

    public double? Brake { get; init; }

    public double? Clutch { get; init; }

    /// <summary>-1 reverse, 0 neutral.</summary>
    public int? Gear { get; init; }

    public double? Rpm { get; init; }

    public double? SpeedMs { get; init; }

    /// <summary>Distance from the start line on the current lap.</summary>
    public double? LapDistance { get; init; }

    public double? X { get; init; }

    public double? Z { get; init; }

    public int? CurrentLap { get; init; }

    /// <summary>The sector the car is in, 1-based (SimHub).</summary>
    public int? CurrentSectorIndex { get; init; }

    public int? CompletedLaps { get; init; }

    public int? Position { get; init; }

    public double? CurrentLapTime { get; init; }

    public double? LastLapTime { get; init; }

    public double? BestLapTime { get; init; }

    public bool? LapValid { get; init; }

    /// <summary>Litres.</summary>
    public double? Fuel { get; init; }

    public double? FuelCapacity { get; init; }

    public bool? InPitLane { get; init; }

    /// <summary>Seconds to the car ahead / behind in the standings.</summary>
    public double? GapAhead { get; init; }

    public double? GapBehind { get; init; }

    public SectorTimes CurrentSectors { get; init; } = SectorTimes.Empty;

    public SectorTimes LastSectors { get; init; } = SectorTimes.Empty;

    public SectorTimes BestSectors { get; init; } = SectorTimes.Empty;

    public TyreReadings? Tyres { get; init; }
}
