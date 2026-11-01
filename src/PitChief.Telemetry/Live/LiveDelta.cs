namespace PitChief.Telemetry.Live;

/// <summary>
/// Live time difference to the reference at the current track distance (positive = slower than the reference) and the
/// lap time it predicts. Both are null without a reference or without distance/lap-time data.
/// </summary>
public readonly record struct LiveDelta(double? DeltaSeconds, double? PredictedLapSeconds, ReferenceChoice Reference);
