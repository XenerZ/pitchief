using System.Text.Json;

namespace PitChief.Bridge.Telemetry;

/// <summary>
/// Typed view of one telemetry message: one property per <c>TelemetryField</c> in
/// <see cref="PitChief.Bridge.Config.TelemetryChannels.All"/>, <see langword="null"/> when the game did not provide
/// the value (missing, JSON null, or of the wrong kind).
/// </summary>
/// <remarks>
/// <c>SessionType</c>, <c>SessionPhase</c> and <c>Flag</c> are CrewChief enums serialised as JSON numbers; they are
/// kept as raw ints and decoded later. <c>GapAhead</c>, <c>GapBehind</c>, <c>LapTimeBest</c> and
/// <c>LapTimePrevious</c> use a negative sentinel in CrewChief for "unavailable" and map to <see langword="null"/>.
/// </remarks>
public sealed record TelemetryFrame
{
    public double? Clutch { get; init; }
    public double? Brake { get; init; }
    public double? Throttle { get; init; }
    public double? Handbrake { get; init; }
    public double? SteeringAngle { get; init; }
    public double? Rpms { get; init; }
    public int? Gear { get; init; }
    public double? SpeedMs { get; init; }
    public double? DistanceRoundTrack { get; init; }
    public double? WorldPosition_x { get; init; }
    public double? WorldPosition_y { get; init; }
    public double? WorldPosition_z { get; init; }
    public int? CurrentLap { get; init; }
    public double? CurrentLapTime { get; init; }
    public double? LapTimePrevious { get; init; }
    public bool? CurrentLapIsValid { get; init; }
    public bool? PreviousLapWasValid { get; init; }
    public string? CarClass { get; init; }
    public double? FuelLeft { get; init; }
    public double? FuelCapacity { get; init; }
    public bool? InPitlane { get; init; }
    public int? Position { get; init; }
    public double? GapAhead { get; init; }
    public double? GapBehind { get; init; }
    public int? SessionType { get; init; }
    public int? SessionPhase { get; init; }
    public double? SessionTimeRemaining { get; init; }
    public int? SessionNumberOfLaps { get; init; }
    public int? CompletedLaps { get; init; }
    public double? LapTimeBest { get; init; }
    public int? Flag { get; init; }

    /// <summary>Reads a frame from a parsed message; never throws, unreadable values become <see langword="null"/>.</summary>
    public static TelemetryFrame From(TelemetryMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var f = message.Fields;

        return new TelemetryFrame
        {
            Clutch = Double(f, nameof(Clutch)),
            Brake = Double(f, nameof(Brake)),
            Throttle = Double(f, nameof(Throttle)),
            Handbrake = Double(f, nameof(Handbrake)),
            SteeringAngle = Double(f, nameof(SteeringAngle)),
            Rpms = Double(f, nameof(Rpms)),
            Gear = Int(f, nameof(Gear)),
            SpeedMs = Double(f, nameof(SpeedMs)),
            DistanceRoundTrack = Double(f, nameof(DistanceRoundTrack)),
            WorldPosition_x = Double(f, nameof(WorldPosition_x)),
            WorldPosition_y = Double(f, nameof(WorldPosition_y)),
            WorldPosition_z = Double(f, nameof(WorldPosition_z)),
            CurrentLap = Int(f, nameof(CurrentLap)),
            CurrentLapTime = Double(f, nameof(CurrentLapTime)),
            LapTimePrevious = NonNegative(Double(f, nameof(LapTimePrevious))),
            CurrentLapIsValid = Bool(f, nameof(CurrentLapIsValid)),
            PreviousLapWasValid = Bool(f, nameof(PreviousLapWasValid)),
            CarClass = String(f, nameof(CarClass)),
            FuelLeft = Double(f, nameof(FuelLeft)),
            FuelCapacity = Double(f, nameof(FuelCapacity)),
            InPitlane = Bool(f, nameof(InPitlane)),
            Position = Int(f, nameof(Position)),
            GapAhead = NonNegative(Double(f, nameof(GapAhead))),
            GapBehind = NonNegative(Double(f, nameof(GapBehind))),
            SessionType = Int(f, nameof(SessionType)),
            SessionPhase = Int(f, nameof(SessionPhase)),
            SessionTimeRemaining = Double(f, nameof(SessionTimeRemaining)),
            SessionNumberOfLaps = Int(f, nameof(SessionNumberOfLaps)),
            CompletedLaps = Int(f, nameof(CompletedLaps)),
            LapTimeBest = NonNegative(Double(f, nameof(LapTimeBest))),
            Flag = Int(f, nameof(Flag)),
        };
    }

    private static double? NonNegative(double? value) => value is >= 0 ? value : null;

    private static double? Double(IReadOnlyDictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out var element) || element.ValueKind != JsonValueKind.Number) return null;
        return element.TryGetDouble(out var value) && double.IsFinite(value) ? value : null;
    }

    private static int? Int(IReadOnlyDictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out var element) || element.ValueKind != JsonValueKind.Number) return null;
        if (element.TryGetInt32(out var whole)) return whole;

        // Integral values written with a decimal point (e.g. 3.0).
        if (!element.TryGetDouble(out var value) || !double.IsFinite(value)) return null;
        return value == Math.Floor(value) && value is >= int.MinValue and <= int.MaxValue ? (int)value : null;
    }

    private static bool? Bool(IReadOnlyDictionary<string, JsonElement> fields, string name)
    {
        if (!fields.TryGetValue(name, out var element)) return null;
        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static string? String(IReadOnlyDictionary<string, JsonElement> fields, string name) =>
        fields.TryGetValue(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
}
