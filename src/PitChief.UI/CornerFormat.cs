using PitChief.Telemetry.Analysis;

namespace PitChief.UI;

/// <summary>Text of corner comparisons shared by the live view and the telemetry view.</summary>
public static class CornerFormat
{
    /// <summary>The coaching remarks of <paramref name="corner"/> as one comma-separated sentence in the current language.</summary>
    public static string CornerComments(this Texts t, CornerComparison corner)
        => string.Join(", ", corner.Comments.Select(c => c.Kind switch
        {
            CornerCommentKind.BrakesEarlier => t.Format("CornerBrakesEarlier", c.Amount),
            CornerCommentKind.SlowerAtApex => t.Format("CornerSlowerAtApex", c.Amount),
            CornerCommentKind.LaterOnThrottle => t.Format("CornerLaterOnThrottle", c.Amount),
            _ => t["CornerLosesOnExit"],
        }));
}
