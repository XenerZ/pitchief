using PitChief.Telemetry.Track;

namespace PitChief.Telemetry.Ideal;

/// <summary>Why there is no ideal line.</summary>
public enum IdealUnavailable
{
    /// <summary>The track has no edges (no game file, too few laps for a corridor).</summary>
    NoEdges,

    /// <summary>The edges miss more than <see cref="MinCurvatureLine.MaxGapShare"/> of the track in one stretch.</summary>
    EdgeGap,

    /// <summary>The track's line is not a closed loop.</summary>
    NotALoop,

    /// <summary>Reading or computing failed (logged).</summary>
    Failed,
}

/// <summary>
/// The ideal line's points (every ~<see cref="MinCurvatureLine.Spacing"/> m, closed loop): position, signed curvature
/// (1/m, positive = turning to the (-tz, tx) side), arc length from the start and the distance along the reference
/// line (to map it onto the player's grid).
/// </summary>
public sealed record IdealPath(
    IReadOnlyList<(double X, double Z)> Points,
    IReadOnlyList<double> Curvature,
    IReadOnlyList<double> ArcLength,
    IReadOnlyList<double> ReferenceDistance,
    double Length);

/// <summary>
/// The minimum-curvature line within the track (spec S3c §2.2): every point may move sideways along the reference
/// line's normal within the edges less <see cref="Margin"/>; the line minimises ∫κ² ds = Σ κ_i²·ds_i. As in the TUM
/// minimum-curvature method, κ is linearised around the current line and the damped least squares are solved for the
/// whole line at once (cyclic pentadiagonal system, direct O(N) solve), the bounds by an active set; adaptive
/// Levenberg-Marquardt with a step cap of <see cref="MaxStep"/>, until a taken step moves less than
/// <see cref="Tolerance"/> at the lowest damping or after <see cref="MaxIterations"/>. Reference points without a
/// position (a learned corridor where too few laps passed) are bridged when they are under
/// <see cref="MaxGapShare"/> of the line.
/// </summary>
public static class MinCurvatureLine
{
    public const double Spacing = 5;
    public const double Margin = 1.0;
    public const double MaxGapShare = 0.03;
    public const int MaxIterations = 400;

    /// <summary>Largest sideways move of a point in one step: keeps the linearisation valid.</summary>
    public const double MaxStep = 1.0;

    /// <summary>Levenberg-Marquardt damping, relative to the mean diagonal of JᵀJ (straights barely change κ when shifted).</summary>
    public const double Damping = 1e-2;
    private const double MinDamping = 1e-9;
    private const double MaxDamping = 1e6;
    public const double Tolerance = 0.01;
    private const int ActiveSetRounds = 12;
    private const double Epsilon = 1e-3;

    public static IdealPath? Solve(TrackGeometry track, out IdealUnavailable? reason)
    {
        reason = null;
        var n = track.Line.Count;
        if (n < 4 || track.Left.Count != n || track.Right.Count != n)
        {
            reason = IdealUnavailable.NoEdges;
            return null;
        }
        var refLine = Bridge(track.Line, out var missing);
        if (refLine is null)
        {
            reason = IdealUnavailable.NoEdges;
            return null;
        }
        if (missing > MaxGapShare * n)
        {
            reason = IdealUnavailable.EdgeGap;
            return null;
        }

        // A closed loop: the last point is about one step from the first.
        var steps = new double[n];
        for (var i = 0; i < n; i++) steps[i] = Dist(refLine[i], refLine[(i + 1) % n]);
        var median = steps.Take(n - 1).OrderBy(s => s).ElementAt((n - 1) / 2);
        if (!(median > 0) || !double.IsFinite(steps.Sum()) || steps[n - 1] > 3 * median)
        {
            reason = IdealUnavailable.NotALoop;
            return null;
        }
        var total = steps.Sum();

        // Widths to either side along the reference normal; NaN where an edge is unknown.
        var wl = new double[n];
        var wr = new double[n];
        for (var i = 0; i < n; i++)
        {
            var (nx, nz) = Normal(refLine[(i - 1 + n) % n], refLine[(i + 1) % n]);
            var p = refLine[i];
            var (l, r) = (track.Left[i], track.Right[i]);
            wr[i] = float.IsFinite(r.X) && float.IsFinite(r.Z) ? (r.X - p.X) * nx + (r.Z - p.Z) * nz : double.NaN;
            wl[i] = float.IsFinite(l.X) && float.IsFinite(l.Z) ? -((l.X - p.X) * nx + (l.Z - p.Z) * nz) : double.NaN;
        }
        if (wl.All(double.IsNaN) || wr.All(double.IsNaN))
        {
            reason = IdealUnavailable.NoEdges;
            return null;
        }
        if (LongestGap(wl, steps) > MaxGapShare * total || LongestGap(wr, steps) > MaxGapShare * total)
        {
            reason = IdealUnavailable.EdgeGap;
            return null;
        }
        FillGaps(wl);
        FillGaps(wr);

        // The reference resampled every ~Spacing metres of its own length.
        var m = Math.Max(8, (int)Math.Round(total / Spacing));
        var h = total / m;
        var rx = new double[m];
        var rz = new double[m];
        var rd = new double[m];
        var lo = new double[m];
        var hi = new double[m];
        var seg = 0;
        var segStart = 0.0;
        for (var k = 0; k < m; k++)
        {
            var s = k * h;
            while (seg < n - 1 && segStart + steps[seg] < s) segStart += steps[seg++];
            var f = steps[seg] > 0 ? (s - segStart) / steps[seg] : 0;
            var (a, b) = (refLine[seg], refLine[(seg + 1) % n]);
            rx[k] = a.X + (b.X - a.X) * f;
            rz[k] = a.Z + (b.Z - a.Z) * f;
            var dB = seg == n - 1 ? a.Distance + steps[seg] : b.Distance;
            rd[k] = a.Distance + (dB - a.Distance) * f;
            var left = wl[seg] + (wl[(seg + 1) % n] - wl[seg]) * f;
            var right = wr[seg] + (wr[(seg + 1) % n] - wr[seg]) * f;
            lo[k] = -(left - Margin);
            hi[k] = right - Margin;
            if (lo[k] > hi[k]) lo[k] = hi[k] = (lo[k] + hi[k]) / 2;
        }
        var nxs = new double[m];
        var nzs = new double[m];
        for (var k = 0; k < m; k++)
        {
            var (ax, az) = (rx[(k - 1 + m) % m], rz[(k - 1 + m) % m]);
            var (bx, bz) = (rx[(k + 1) % m], rz[(k + 1) % m]);
            var (tx, tz) = (bx - ax, bz - az);
            var t = Math.Sqrt(tx * tx + tz * tz);
            (nxs[k], nzs[k]) = t > 0 ? (-tz / t, tx / t) : (0, 0);
        }

        var line = new Line(rx, rz, nxs, nzs);
        var alpha = new double[m];
        for (var k = 0; k < m; k++) alpha[k] = Math.Clamp(0, lo[k], hi[k]);
        // Levenberg-Marquardt: a step that lowers Σκ²ds is taken and the damping eased, one that does not is dropped
        // and the damping raised; done when a taken step moves less than Tolerance at the lowest damping.
        var damping = Damping;
        var cost = Cost(line, alpha);
        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            var next = Step(line, alpha, lo, hi, damping);
            var nextCost = Cost(line, next);
            if (nextCost < cost)
            {
                var change = 0.0;
                for (var k = 0; k < m; k++) change = Math.Max(change, Math.Abs(next[k] - alpha[k]));
                alpha = next;
                cost = nextCost;
                if (change < Tolerance && damping <= MinDamping) break;
                damping = Math.Max(damping / 3, MinDamping);
            }
            else
            {
                if (damping >= MaxDamping) break;
                damping = Math.Min(damping * 4, MaxDamping);
            }
        }

        // The result.
        var points = new (double X, double Z)[m];
        for (var k = 0; k < m; k++) points[k] = line.At(k, alpha[k]);
        var raw = new double[m];
        var arc = new double[m];
        var length = 0.0;
        for (var k = 0; k < m; k++)
        {
            raw[k] = Kappa(points[(k - 1 + m) % m], points[k], points[(k + 1) % m]);
            arc[k] = length;
            length += Dist(points[k], points[(k + 1) % m]);
        }
        // Smoothed over ±2 points: resampling a polygonal reference leaves a few % of noise in the curvature.
        var curvature = new double[m];
        for (var k = 0; k < m; k++)
        {
            var sum = 0.0;
            for (var j = -2; j <= 2; j++) sum += raw[(k + j + m) % m];
            curvature[k] = sum / 5;
        }
        return new IdealPath(points, curvature, arc, rd, length);
    }

    /// <summary>The reference line, its normals and a point moved sideways.</summary>
    private sealed record Line(double[] X, double[] Z, double[] Nx, double[] Nz)
    {
        public int Count => X.Length;

        public (double X, double Z) At(int k, double alpha) => (X[k] + Nx[k] * alpha, Z[k] + Nz[k] * alpha);
    }

    /// <summary>One Gauss-Newton step of Σ κ_i² ds_i within the bounds (active set: clamp, fix, solve again).</summary>
    private static double[] Step(Line line, double[] alpha, double[] lo, double[] hi, double damping)
    {
        var m = line.Count;
        // Residuals r_i = κ_i √ds_i and their Jacobian (3 neighbours) by central differences.
        var r = new double[m];
        var jac = new double[m, 3];   // ∂r_i/∂α_{i-1}, ∂α_i, ∂α_{i+1}
        for (var i = 0; i < m; i++)
        {
            r[i] = Residual(line, alpha, i);
            for (var c = 0; c < 3; c++)
            {
                var j = (i - 1 + c + m) % m;
                var keep = alpha[j];
                alpha[j] = keep + Epsilon;
                var up = Residual(line, alpha, i);
                alpha[j] = keep - Epsilon;
                var down = Residual(line, alpha, i);
                alpha[j] = keep;
                jac[i, c] = (up - down) / (2 * Epsilon);
            }
        }

        var diag = 0.0;
        for (var i = 0; i < m; i++)
            for (var c = 0; c < 3; c++) diag += jac[i, c] * jac[i, c];
        var ridge = damping * Math.Max(diag / m, 1e-12);

        var fixedTo = new double?[m];
        var delta = new double[m];
        for (var round = 0; round < ActiveSetRounds; round++)
        {
            delta = SolveFree(jac, r, fixedTo, m, ridge);
            var largest = 0.0;
            for (var k = 0; k < m; k++) if (fixedTo[k] is null) largest = Math.Max(largest, Math.Abs(delta[k]));
            if (largest > MaxStep) for (var k = 0; k < m; k++) if (fixedTo[k] is null) delta[k] *= MaxStep / largest;
            var violated = false;
            for (var k = 0; k < m; k++)
            {
                if (fixedTo[k] is not null) continue;
                var next = alpha[k] + delta[k];
                if (next < lo[k] - 1e-9) { fixedTo[k] = lo[k] - alpha[k]; violated = true; }
                else if (next > hi[k] + 1e-9) { fixedTo[k] = hi[k] - alpha[k]; violated = true; }
            }
            if (!violated) break;
        }

        var result = new double[m];
        for (var k = 0; k < m; k++) result[k] = Math.Clamp(alpha[k] + (fixedTo[k] ?? delta[k]), lo[k], hi[k]);
        return result;
    }

    /// <summary>
    /// (JᵀJ + ridge) Δ = −Jᵀr with the fixed entries of Δ given. The matrix is cyclic pentadiagonal (each residual
    /// touches three neighbours): solved directly, O(N) — banded Cholesky of all but the last two unknowns, which are
    /// eliminated as a border (they carry the wrap-around of the closed loop). A fixed unknown becomes an identity row.
    /// </summary>
    private static double[] SolveFree(double[,] jac, double[] r, double?[] fixedTo, int m, double ridge)
    {
        // A = JᵀJ + ridge·I as three cyclic diagonals: A(k,k), A(k,k+1), A(k,k+2).
        var a0 = new double[m];
        var a1 = new double[m];
        var a2 = new double[m];
        var b = new double[m];
        for (var row = 0; row < m; row++)
        {
            for (var c1 = 0; c1 < 3; c1++)
            {
                var i = (row - 1 + c1 + m) % m;
                b[i] -= jac[row, c1] * r[row];
                for (var c2 = c1; c2 < 3; c2++)
                {
                    var v = jac[row, c1] * jac[row, c2];
                    switch (c2 - c1)
                    {
                        case 0: a0[i] += v; break;
                        case 1: a1[i] += v; break;
                        default: a2[i] += v; break;
                    }
                }
            }
        }
        for (var k = 0; k < m; k++) a0[k] += ridge;

        double Raw(int i, int j)
        {
            var d = ((j - i) % m + m) % m;
            return d switch
            {
                0 => a0[i],
                1 => a1[i],
                2 => a2[i],
                _ when d == m - 1 => a1[j],
                _ when d == m - 2 => a2[j],
                _ => 0,
            };
        }

        // Fixed unknowns: their known value moves to the right-hand side, their row and column become the identity.
        for (var k = 0; k < m; k++)
        {
            if (fixedTo[k] is not { } v) continue;
            for (var d = -2; d <= 2; d++)
            {
                if (d == 0) continue;
                var j = (k + d + m) % m;
                if (fixedTo[j] is null) b[j] -= Raw(j, k) * v;
            }
        }
        for (var k = 0; k < m; k++) if (fixedTo[k] is { } v) b[k] = v;
        double A(int i, int j) => i == j && fixedTo[i] is not null ? 1 : fixedTo[i] is not null || fixedTo[j] is not null ? 0 : Raw(i, j);

        // Banded Cholesky of the first n unknowns (no wrap-around inside them).
        var n = m - 2;
        var l0 = new double[n];
        var l1 = new double[n];
        var l2 = new double[n];
        for (var i = 0; i < n; i++)
        {
            l2[i] = i >= 2 ? A(i, i - 2) / l0[i - 2] : 0;
            l1[i] = i >= 1 ? (A(i, i - 1) - (i >= 2 ? l2[i] * l1[i - 1] : 0)) / l0[i - 1] : 0;
            l0[i] = Math.Sqrt(Math.Max(A(i, i) - l1[i] * l1[i] - l2[i] * l2[i], 1e-18));
        }
        double[] SolveB(double[] rhs)
        {
            var y = new double[n];
            for (var i = 0; i < n; i++)
                y[i] = (rhs[i] - (i >= 1 ? l1[i] * y[i - 1] : 0) - (i >= 2 ? l2[i] * y[i - 2] : 0)) / l0[i];
            var x = new double[n];
            for (var i = n - 1; i >= 0; i--)
                x[i] = (y[i] - (i + 1 < n ? l1[i + 1] * x[i + 1] : 0) - (i + 2 < n ? l2[i + 2] * x[i + 2] : 0)) / l0[i];
            return x;
        }

        // The border: the last two unknowns.
        var (p, q) = (m - 2, m - 1);
        var c0 = new double[n];
        var c1v = new double[n];
        var top = new double[n];
        for (var i = 0; i < n; i++)
        {
            c0[i] = A(i, p);
            c1v[i] = A(i, q);
            top[i] = b[i];
        }
        var z = SolveB(top);
        var y0 = SolveB(c0);
        var y1 = SolveB(c1v);
        var s00 = A(p, p) - Dot(c0, y0);
        var s01 = A(p, q) - Dot(c0, y1);
        var s11 = A(q, q) - Dot(c1v, y1);
        var g0 = b[p] - Dot(c0, z);
        var g1 = b[q] - Dot(c1v, z);
        var det = s00 * s11 - s01 * s01;
        var xp = Math.Abs(det) > 1e-300 ? (g0 * s11 - s01 * g1) / det : 0;
        var xq = Math.Abs(det) > 1e-300 ? (s00 * g1 - s01 * g0) / det : 0;

        var result = new double[m];
        for (var i = 0; i < n; i++) result[i] = z[i] - y0[i] * xp - y1[i] * xq;
        result[p] = xp;
        result[q] = xq;
        for (var k = 0; k < m; k++) if (fixedTo[k] is { } f) result[k] = f;
        return result;
    }

    private static double Cost(Line line, double[] alpha)
    {
        var sum = 0.0;
        for (var i = 0; i < line.Count; i++)
        {
            var r = Residual(line, alpha, i);
            sum += r * r;
        }
        return sum;
    }

    private static double Residual(Line line, double[] alpha, int i)
    {
        var m = line.Count;
        var a = line.At((i - 1 + m) % m, alpha[(i - 1 + m) % m]);
        var p = line.At(i, alpha[i]);
        var b = line.At((i + 1) % m, alpha[(i + 1) % m]);
        var ds = (Dist(a, p) + Dist(p, b)) / 2;
        return ds > 0 ? Turn(a, p, b) / ds * Math.Sqrt(ds) : 0;
    }

    /// <summary>Signed curvature: turn between the two segments over their mean length.</summary>
    private static double Kappa((double X, double Z) a, (double X, double Z) p, (double X, double Z) b)
    {
        var ds = (Dist(a, p) + Dist(p, b)) / 2;
        return ds > 0 ? Turn(a, p, b) / ds : 0;
    }

    private static double Turn((double X, double Z) a, (double X, double Z) p, (double X, double Z) b)
    {
        var (ux, uz) = (p.X - a.X, p.Z - a.Z);
        var (vx, vz) = (b.X - p.X, b.Z - p.Z);
        return Math.Atan2(ux * vz - uz * vx, ux * vx + uz * vz);
    }

    private static (double X, double Z) Normal(TrackPoint a, TrackPoint b)
    {
        var (tx, tz) = ((double)b.X - a.X, (double)b.Z - a.Z);
        var t = Math.Sqrt(tx * tx + tz * tz);
        return t > 0 ? (-tz / t, tx / t) : (0, 0);
    }

    /// <summary>
    /// The reference line with points that have no position filled in linearly between the nearest ones that do (by
    /// index, cyclic); <paramref name="missing"/> = how many were filled; null when no point has a position.
    /// </summary>
    private static List<TrackPoint>? Bridge(IReadOnlyList<TrackPoint> line, out int missing)
    {
        var n = line.Count;
        static bool Ok(TrackPoint p) => float.IsFinite(p.X) && float.IsFinite(p.Z) && float.IsFinite(p.Distance);
        var known = Enumerable.Range(0, n).Where(i => Ok(line[i])).ToList();
        missing = n - known.Count;
        if (known.Count == 0) return null;
        if (missing == 0) return [.. line];
        var result = new List<TrackPoint>(n);
        for (var i = 0; i < n; i++)
        {
            if (Ok(line[i])) { result.Add(line[i]); continue; }
            var before = known.LastOrDefault(k => k < i, known[^1]);
            var after = known.FirstOrDefault(k => k > i, known[0]);
            var span = (after - before + n) % n;
            var f = span == 0 ? 0 : (double)((i - before + n) % n) / span;
            var (a, b) = (line[before], line[after]);
            // Across the start line the next known point's distance wraps: continue at the line's mean step instead.
            var meanStep = known.Count > 1 && known[^1] > known[0] ? (line[known[^1]].Distance - line[known[0]].Distance) / (known[^1] - known[0]) : 0;
            var db = b.Distance >= a.Distance ? b.Distance : a.Distance + span * meanStep;
            result.Add(new TrackPoint((float)(a.Distance + (db - a.Distance) * f), (float)(a.X + (b.X - a.X) * f), (float)(a.Z + (b.Z - a.Z) * f)));
        }
        return result;
    }

    /// <summary>The longest run of NaN widths (cyclic), in metres of the reference line.</summary>
    private static double LongestGap(double[] w, double[] steps)
    {
        var n = w.Length;
        var start = Array.FindIndex(w, double.IsFinite);
        if (start < 0) return double.PositiveInfinity;
        double longest = 0, run = 0;
        for (var k = 1; k <= n; k++)
        {
            var i = (start + k) % n;
            if (double.IsNaN(w[i])) run += steps[(i - 1 + n) % n];
            else
            {
                if (run > 0) longest = Math.Max(longest, run + steps[(i - 1 + n) % n]);
                run = 0;
            }
        }
        return longest;
    }

    /// <summary>NaN widths linear between the nearest known ones (cyclic, by index).</summary>
    private static void FillGaps(double[] w)
    {
        var n = w.Length;
        var known = Enumerable.Range(0, n).Where(i => double.IsFinite(w[i])).ToList();
        if (known.Count == n) return;
        var copy = (double[])w.Clone();
        for (var i = 0; i < n; i++)
        {
            if (double.IsFinite(copy[i])) continue;
            var before = known.LastOrDefault(k => k < i, known[^1]);
            var after = known.FirstOrDefault(k => k > i, known[0]);
            var span = (after - before + n) % n;
            var at = (i - before + n) % n;
            w[i] = span == 0 ? copy[before] : copy[before] + (copy[after] - copy[before]) * at / span;
        }
    }

    private static double Dist(TrackPoint a, TrackPoint b) => Math.Sqrt(((double)a.X - b.X) * (a.X - b.X) + ((double)a.Z - b.Z) * (a.Z - b.Z));

    private static double Dist((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    private static double Dot(double[] a, double[] b)
    {
        var s = 0.0;
        for (var i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}
