using PitChief.Telemetry.Ideal;
using PitChief.Telemetry.Track;

namespace PitChief.Tests.Ideal;

public sealed class MinCurvatureLineTests
{
    /// <summary>
    /// A track from a closed reference line (points every ~2 m) with constant widths; Right lies on the (-tz, tx) side,
    /// as in <see cref="TrackGeometry"/>.
    /// </summary>
    private static TrackGeometry Track(IReadOnlyList<(double X, double Z)> line, double left, double right, Func<int, bool>? hole = null)
    {
        var n = line.Count;
        var points = new List<TrackPoint>(n);
        var lefts = new List<EdgePoint>(n);
        var rights = new List<EdgePoint>(n);
        var d = 0.0;
        for (var i = 0; i < n; i++)
        {
            var (x, z) = line[i];
            if (i > 0) d += Math.Sqrt(Math.Pow(x - line[i - 1].X, 2) + Math.Pow(z - line[i - 1].Z, 2));
            var next = line[(i + 1) % n];
            var (tx, tz) = (next.X - x, next.Z - z);
            var t = Math.Sqrt(tx * tx + tz * tz);
            var (nx, nz) = (-tz / t, tx / t);
            points.Add(new TrackPoint((float)d, (float)x, (float)z));
            var gone = hole?.Invoke(i) == true;
            rights.Add(gone ? new EdgePoint(float.NaN, float.NaN) : new EdgePoint((float)(x + nx * right), (float)(z + nz * right)));
            lefts.Add(gone ? new EdgePoint(float.NaN, float.NaN) : new EdgePoint((float)(x - nx * left), (float)(z - nz * left)));
        }
        return new TrackGeometry(points, lefts, rights, d, TrackGeometrySource.GameFile);
    }

    /// <summary>Counter-clockwise circle (its right side, (-tz, tx), points to the centre).</summary>
    private static List<(double X, double Z)> Circle(double r, int n = 900)
        => [.. Enumerable.Range(0, n).Select(i => (r * Math.Cos(2 * Math.PI * i / n), r * Math.Sin(2 * Math.PI * i / n)))];

    /// <summary>A square of side <paramref name="side"/> m with 90° corners of radius <paramref name="r"/>, counter-clockwise.</summary>
    private static List<(double X, double Z)> RoundedSquare(double side, double r, double step = 2)
    {
        var pts = new List<(double, double)>();
        (double X, double Z)[] centres = [(side, 0), (side, side), (0, side), (0, 0)];
        for (var c = 0; c < 4; c++)
        {
            var a0 = -Math.PI / 2 + c * Math.PI / 2;
            var (sx, sz) = (centres[(c + 3) % 4].X + r * Math.Cos(a0), centres[(c + 3) % 4].Z + r * Math.Sin(a0));
            var (ex, ez) = (centres[c].X + r * Math.Cos(a0), centres[c].Z + r * Math.Sin(a0));
            var len = Math.Sqrt((ex - sx) * (ex - sx) + (ez - sz) * (ez - sz));
            for (var s = 0.0; s < len; s += step) pts.Add((sx + (ex - sx) * s / len, sz + (ez - sz) * s / len));
            for (var a = a0; a < a0 + Math.PI / 2; a += step / r) pts.Add((centres[c].X + r * Math.Cos(a), centres[c].Z + r * Math.Sin(a)));
        }
        return pts;
    }

    private static double Radius((double X, double Z) p) => Math.Sqrt(p.X * p.X + p.Z * p.Z);

    [Fact]
    public void On_a_circle_the_line_takes_the_outside()
    {
        var path = MinCurvatureLine.Solve(Track(Circle(300), 6, 6), out var why);

        Assert.Null(why);
        Assert.All(path!.Points, p => Assert.Equal(305, Radius(p), 0.2));
    }

    [Fact]
    public void A_corner_is_taken_outside_inside_outside()
    {
        // 90° corner around (300, 0), radius 30, width ±8: inner bound 23 m from its centre, outer 37 m.
        var path = MinCurvatureLine.Solve(Track(RoundedSquare(300, 30), 8, 8), out _)!;

        var apex = path.Points.Where(p => p.X > 300 && p.Z < 0)
            .MinBy(p => Math.Abs(Math.Atan2(p.Z, p.X - 300) + Math.PI / 4));
        Assert.InRange(Math.Sqrt(Math.Pow(apex.X - 300, 2) + apex.Z * apex.Z), 22.9, 23.8);
        // 100 m before the corner on the bottom straight (z = −30 ± 7): towards the outside (more negative z).
        var entry = path.Points.Where(p => p.Z < 0 && p.X < 300).MinBy(p => Math.Abs(p.X - 200));
        Assert.True(entry.Z < -34, $"entry z {entry.Z:0.0}");
    }

    [Fact]
    public void A_hairpin_line_is_less_curved_than_hugging_its_outside()
    {
        // Between parallel straights the line starts turning on the straights; it must beat the plain outside line
        // (the same stadium with the reference on its outside edge and no room to either side).
        static List<(double X, double Z)> Stadium(double r)
        {
            var pts = new List<(double X, double Z)>();
            for (var s = 0.0; s < 400; s += 2) pts.Add((s, -r));
            for (var a = -Math.PI / 2; a < Math.PI / 2; a += 2 / r) pts.Add((400 + r * Math.Cos(a), r * Math.Sin(a)));
            for (var s = 400.0; s > 0; s -= 2) pts.Add((s, r));
            for (var a = Math.PI / 2; a < 3 * Math.PI / 2; a += 2 / r) pts.Add((r * Math.Cos(a), r * Math.Sin(a)));
            return pts;
        }
        static double Bending(IdealPath p) => p.Curvature.Sum(k => k * k) * p.Length / p.Points.Count;

        var free = MinCurvatureLine.Solve(Track(Stadium(30), 8, 8), out _)!;
        var outside = MinCurvatureLine.Solve(Track(Stadium(37), MinCurvatureLine.Margin, MinCurvatureLine.Margin), out _)!;

        Assert.True(Bending(free) < Bending(outside), $"{Bending(free):0.0000} vs {Bending(outside):0.0000}");
        Assert.True(free.Points.Max(p => p.X) <= 437.1);
    }

    [Fact]
    public void The_line_never_leaves_the_track()
    {
        var wiggly = Enumerable.Range(0, 1500).Select(i =>
        {
            var a = 2 * Math.PI * i / 1500;
            var r = 400 + 60 * Math.Sin(3 * a) + 25 * Math.Sin(7 * a + 1);
            return (r * Math.Cos(a), r * Math.Sin(a));
        }).ToList();
        var track = Track(wiggly, 5, 5);

        var path = MinCurvatureLine.Solve(track, out _)!;

        foreach (var p in path.Points)
        {
            var nearest = wiggly.Min(q => Math.Sqrt(Math.Pow(q.Item1 - p.X, 2) + Math.Pow(q.Item2 - p.Z, 2)));
            Assert.True(nearest <= 5 - MinCurvatureLine.Margin + 0.25, $"{nearest:0.00} m from the reference line");
        }
    }

    [Fact]
    public void Asymmetric_widths_are_honoured()
    {
        // Reference line near the inner edge: 10 m to the outside (left), 1 m to the inside (right) → outside at 309 m.
        var path = MinCurvatureLine.Solve(Track(Circle(300), 10, 1), out _)!;

        Assert.All(path.Points, p => Assert.InRange(Radius(p), 300 - 0.01, 309.2));
        Assert.Equal(309, path.Points.Average(Radius), 0.3);
    }

    [Fact]
    public void Short_edge_gaps_are_filled_and_long_ones_give_none()
    {
        var shortGap = MinCurvatureLine.Solve(Track(Circle(300), 6, 6, i => i is >= 100 and < 109), out var why);   // 1 %
        Assert.NotNull(shortGap);
        Assert.Null(why);

        var longGap = MinCurvatureLine.Solve(Track(Circle(300), 6, 6, i => i is >= 100 and < 145), out why);         // 5 %
        Assert.Null(longGap);
        Assert.Equal(IdealUnavailable.EdgeGap, why);
    }

    [Fact]
    public void An_open_line_is_not_a_loop()
    {
        var open = Enumerable.Range(0, 500).Select(i => (i * 2.0, 0.0)).ToList();

        Assert.Null(MinCurvatureLine.Solve(Track(open, 5, 5), out var why));
        Assert.Equal(IdealUnavailable.NotALoop, why);
    }

    [Fact]
    public void Arc_length_and_reference_distance_run_along_the_lap()
    {
        var path = MinCurvatureLine.Solve(Track(Circle(300), 6, 6), out _)!;

        Assert.Equal(2 * Math.PI * 305, path.Length, 0);
        for (var i = 1; i < path.Points.Count; i++)
        {
            Assert.True(path.ArcLength[i] > path.ArcLength[i - 1]);
            Assert.True(path.ReferenceDistance[i] > path.ReferenceDistance[i - 1]);
        }
        Assert.All(path.Curvature, k => Assert.InRange(Math.Abs(k), 0.98 / 305, 1.02 / 305));
    }

    [Fact]
    public void Missing_reference_points_are_bridged_not_turned_into_nan()
    {
        // Final review: a learned corridor has NaN line points where fewer than 3 laps had positions.
        var track = Track(Circle(300), 6, 6);
        var line = track.Line.Select((p, i) => i is >= 200 and < 203 ? new TrackPoint(float.NaN, float.NaN, float.NaN) : p).ToList();
        var edgesL = track.Left.Select((p, i) => i is >= 200 and < 203 ? new EdgePoint(float.NaN, float.NaN) : p).ToList();
        var edgesR = track.Right.Select((p, i) => i is >= 200 and < 203 ? new EdgePoint(float.NaN, float.NaN) : p).ToList();

        var path = MinCurvatureLine.Solve(new TrackGeometry(line, edgesL, edgesR, track.Length, TrackGeometrySource.Laps), out var why);

        Assert.Null(why);
        Assert.True(double.IsFinite(path!.Length) && path.Length > 1800);
        Assert.All(path.Points, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Z)));
    }
}
