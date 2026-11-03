using System.Globalization;
using PitChief.Telemetry.Laps;

namespace PitChief.UI.Components;

/// <summary>
/// World positions (X across, Z down) into an SVG box <see cref="ViewSize"/> wide or high, aspect ratio kept, with a
/// <see cref="Pad"/> margin. Points without a position (NaN) are ignored.
/// </summary>
public sealed record TrackProjection(double MinX, double MinZ, double Scale, double Width, double Height)
{
    public const double ViewSize = 1000;
    public const double Pad = 40;

    public string ViewBox => string.Create(CultureInfo.InvariantCulture, $"0 0 {Width + 2 * Pad:0.#} {Height + 2 * Pad:0.#}");

    public double FullWidth => Width + 2 * Pad;

    public double FullHeight => Height + 2 * Pad;

    public (double X, double Y) Map(double x, double z) => (Pad + (x - MinX) * Scale, Pad + (z - MinZ) * Scale);

    public static bool Finite(LapPoint p) => float.IsFinite(p.X) && float.IsFinite(p.Z);

    /// <summary>Null with fewer than two positions or no extent.</summary>
    public static TrackProjection? Of(IEnumerable<LapPoint> points)
    {
        double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
        var count = 0;
        foreach (var p in points)
        {
            if (!Finite(p)) continue;
            count++;
            minX = Math.Min(minX, p.X);
            maxX = Math.Max(maxX, p.X);
            minZ = Math.Min(minZ, p.Z);
            maxZ = Math.Max(maxZ, p.Z);
        }

        if (count < 2) return null;
        var extent = Math.Max(maxX - minX, maxZ - minZ);
        if (!(extent > 0)) return null;
        var scale = ViewSize / extent;
        return new TrackProjection(minX, minZ, scale, (maxX - minX) * scale, (maxZ - minZ) * scale);
    }
}
