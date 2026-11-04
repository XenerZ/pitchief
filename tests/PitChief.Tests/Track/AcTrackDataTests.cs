using PitChief.Telemetry.Track;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Track;

public sealed class AcTrackDataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pitchief-ac-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Reads_line_and_edges_of_a_version_7_file()
    {
        var path = Path.Combine(_dir, "fast_lane.ai");
        var circle = FastLaneFile.Circle();
        FastLaneFile.Write(path, circle, sideR: 9, sideL: 2);

        var g = AcTrackData.Read(path);

        Assert.NotNull(g);
        Assert.Equal(400, g!.Line.Count);
        Assert.Equal(400, g.Left.Count);
        Assert.Equal(400, g.Right.Count);
        Assert.Equal(TrackGeometrySource.GameFile, g.Source);
        Assert.Equal(circle[^1].Distance, g.Length, 1);
        for (var i = 0; i < 400; i += 37)
        {
            var p = g.Line[i];
            Assert.Equal(9, Dist(p.X, p.Z, g.Right[i].X, g.Right[i].Z), 1);
            Assert.Equal(2, Dist(p.X, p.Z, g.Left[i].X, g.Left[i].Z), 1);
            // Counter-clockwise: n = (-tz, tx) points to the centre, so the right edge is inside the circle.
            Assert.True(Math.Sqrt(g.Right[i].X * g.Right[i].X + g.Right[i].Z * g.Right[i].Z) < 300);
        }
    }

    [Fact]
    public void Other_version_or_truncated_file_gives_null()
    {
        var old = Path.Combine(_dir, "v6.ai");
        FastLaneFile.Write(old, FastLaneFile.Circle(), 5, 5, version: 6);
        Assert.Null(AcTrackData.Read(old));

        var cut = Path.Combine(_dir, "cut.ai");
        FastLaneFile.Write(cut, FastLaneFile.Circle(), 5, 5);
        var bytes = File.ReadAllBytes(cut);
        File.WriteAllBytes(cut, bytes[..(16 + 400 * 20 + 4 + 200 * 72)]);
        Assert.Null(AcTrackData.Read(cut));

        Assert.Null(AcTrackData.Read(Path.Combine(_dir, "missing.ai")));
    }

    [Theory]
    [InlineData("ks_monza66-junior", "ks_monza66/junior")]
    [InlineData("magione", "magione")]
    [InlineData("ks_monza66:junior", "ks_monza66/junior")]
    [InlineData("a-b-c", "a-b/c")]
    public void Track_id_maps_to_the_fast_lane_folder(string trackId, string folder)
    {
        var expected = Path.Combine(_dir, "content", "tracks", folder.Replace('/', Path.DirectorySeparatorChar), "ai", "fast_lane.ai");
        FastLaneFile.Write(expected, FastLaneFile.Circle(), 5, 5);
        Directory.CreateDirectory(Path.Combine(_dir, "content", "tracks", "a")); // a decoy "a" without the layout

        Assert.Equal(Path.GetFullPath(expected), Path.GetFullPath(AcTrackData.FindFastLane(_dir, trackId)!));
    }

    private static double Dist(float x1, float z1, float x2, float z2) => Math.Sqrt((x1 - x2) * (x1 - x2) + (z1 - z2) * (z1 - z2));
}
