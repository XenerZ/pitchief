namespace PitChief.Telemetry.Analysis;

public enum CornerCommentKind
{
    BrakesEarlier,
    SlowerAtApex,
    LaterOnThrottle,
    LosesOnExit,
}

/// <summary>A coaching remark; <see cref="Amount"/> is a positive magnitude (metres or km/h, 0 for exit loss).</summary>
public readonly record struct CornerComment(CornerCommentKind Kind, double Amount);
