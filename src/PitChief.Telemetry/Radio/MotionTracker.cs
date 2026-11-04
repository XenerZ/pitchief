namespace PitChief.Telemetry.Radio;

/// <summary>
/// The player's car as the radio needs it: unit heading on the X/Z plane, lateral acceleration in g, whether the
/// driving is calm (no cornering for <see cref="MotionTracker.CalmAfter"/>), and whether the car just jumped (a
/// teleport to the pits, a restart): then everything starts over.
/// </summary>
public sealed record MotionSample(double HeadingX, double HeadingZ, double LateralG, bool Calm, bool Teleported)
{
    public static MotionSample Teleport { get; } = new(0, 0, 0, false, true);
}

/// <summary>Heading and cornering from the player's successive X/Z positions (SimHub gives no yaw or g for every game).</summary>
public sealed class MotionTracker
{
    /// <summary>Movement from which the heading is known.</summary>
    public const double MinHeadingMove = 1;

    /// <summary>Spacing of the points the path's curvature is measured on (less is too noisy).</summary>
    public const double CurvatureStep = 2;

    public const double TeleportDistance = 50;
    public const double CalmLateralG = 0.3;
    public static readonly TimeSpan CalmAfter = TimeSpan.FromSeconds(1);

    private const double G = 9.81;

    private readonly List<(double X, double Z)> _anchors = [];
    private (double X, double Z)? _last;
    private DateTimeOffset? _calmSince;

    public void Reset()
    {
        _anchors.Clear();
        _last = null;
        _calmSince = null;
    }

    /// <summary>The motion after this sample; null until the car has moved <see cref="MinHeadingMove"/>.</summary>
    public MotionSample? Update(double x, double z, double speedMs, DateTimeOffset at)
    {
        if (_last is { } prev && Distance(prev, (x, z)) > TeleportDistance)
        {
            Reset();
            _last = (x, z);
            _anchors.Add((x, z));
            return MotionSample.Teleport;
        }

        _last = (x, z);
        if (_anchors.Count == 0 || Distance(_anchors[^1], (x, z)) >= CurvatureStep)
        {
            _anchors.Add((x, z));
            if (_anchors.Count > 3) _anchors.RemoveAt(0);
        }

        // The newest earlier point at least MinHeadingMove away gives the heading.
        var from = Enumerable.Range(0, _anchors.Count).Reverse().Select(i => _anchors[i])
            .FirstOrDefault(a => Distance(a, (x, z)) >= MinHeadingMove, (X: double.NaN, Z: double.NaN));
        if (double.IsNaN(from.X)) return null;
        var length = Distance(from, (x, z));

        double? lateral = _anchors.Count == 3 ? speedMs * speedMs * Curvature(_anchors[0], _anchors[1], _anchors[2]) / G : null;
        if (lateral is { } g && g < CalmLateralG) _calmSince ??= at;
        else _calmSince = null;

        var calm = _calmSince is { } since && at - since >= CalmAfter;
        return new MotionSample((x - from.X) / length, (z - from.Z) / length, lateral ?? 0, calm, false);
    }

    /// <summary>Menger curvature (1 / radius) of three points.</summary>
    private static double Curvature((double X, double Z) a, (double X, double Z) b, (double X, double Z) c)
    {
        var area2 = Math.Abs((b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X));
        var product = Distance(a, b) * Distance(b, c) * Distance(a, c);
        return product > 1e-9 ? 2 * area2 / product : 0;
    }

    private static double Distance((double X, double Z) a, (double X, double Z) b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
