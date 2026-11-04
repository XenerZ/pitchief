namespace PitChief.Tests.TestSupport;

/// <summary>Writes a synthetic Assetto Corsa <c>fast_lane.ai</c> (layout in spec §4.3a); game files never go in the repo.</summary>
public static class FastLaneFile
{
    public static void Write(string path, IReadOnlyList<(float X, float Z, float Distance)> line, float sideR, float sideL, int version = 7)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new BinaryWriter(File.Create(path));
        w.Write(version);
        w.Write(line.Count);
        w.Write(0);
        w.Write(0);
        for (var i = 0; i < line.Count; i++)
        {
            w.Write(line[i].X);
            w.Write(0f);
            w.Write(line[i].Z);
            w.Write(line[i].Distance);
            w.Write(i);
        }
        w.Write(line.Count);
        for (var i = 0; i < line.Count; i++)
        {
            for (var k = 0; k < 18; k++)
                w.Write(k switch { 0 => 20f, 5 => sideL, 6 => sideR, _ => 0f });
        }
        w.Write(new byte[64]); // the AI grid that follows in real files; ignored
    }

    /// <summary>A circle of <paramref name="count"/> points, radius <paramref name="radius"/>, counter-clockwise in X/Z.</summary>
    public static List<(float X, float Z, float Distance)> Circle(int count = 400, double radius = 300)
        => [.. Enumerable.Range(0, count).Select(i =>
        {
            var a = 2 * Math.PI * i / count;
            return ((float)(radius * Math.Cos(a)), (float)(radius * Math.Sin(a)), (float)(2 * Math.PI * radius * i / count));
        })];
}
