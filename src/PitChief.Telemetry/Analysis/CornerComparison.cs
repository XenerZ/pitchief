namespace PitChief.Telemetry.Analysis;

/// <param name="Corner">The corner compared.</param>
/// <param name="TimeLossSeconds">Delta growth from corner entry to exit (positive = A lost time).</param>
/// <param name="BrakePointDiffMeters">Positive = A brakes earlier than B; null without brake data.</param>
/// <param name="ThrottlePointDiffMeters">Positive = A gets on the throttle later than B; null without throttle data.</param>
/// <param name="ApexSpeedDiffKmh">A minus B (negative = A slower).</param>
/// <param name="Comments">Coaching remarks that passed their thresholds.</param>
public sealed record CornerComparison(
    Corner Corner,
    double TimeLossSeconds,
    double? BrakePointDiffMeters,
    double? ThrottlePointDiffMeters,
    double ApexSpeedDiffKmh,
    IReadOnlyList<CornerComment> Comments);
