namespace PitChief.Bridge.State;

/// <summary>
/// Fuel numbers for the pitboard. <see langword="null"/> means "no data" (the game reports no fuel, no consumption
/// sample yet, or the race length is unknown).
/// </summary>
/// <param name="FuelLeft">Fuel in the tank, in the game's unit (litres).</param>
/// <param name="AveragePerLap">Mean consumption over the last counted laps.</param>
/// <param name="LapsOfFuel"><c>FuelLeft / AveragePerLap</c>.</param>
/// <param name="FuelToFinish">Fuel still to add to reach the flag plus the reserve; never negative.</param>
/// <param name="SampleLaps">Number of counted laps behind <paramref name="AveragePerLap"/> (0 when none).</param>
public sealed record FuelEstimate(
    double? FuelLeft,
    double? AveragePerLap,
    double? LapsOfFuel,
    double? FuelToFinish,
    int SampleLaps)
{
    /// <summary>No data at all.</summary>
    public static FuelEstimate None { get; } = new(null, null, null, null, 0);
}
