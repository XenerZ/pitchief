namespace PitChief.Telemetry.Analysis;

/// <param name="Delta">t_A(i) - t_B(i) for every point.</param>
/// <param name="Corners">Sorted by time loss, descending.</param>
public sealed record LapComparison(IReadOnlyList<double> Delta, IReadOnlyList<CornerComparison> Corners);
