using PitChief.Telemetry.Track;

namespace PitChief.Tests.Track;

public sealed class TrackGeometryCodecTests
{
    private static TrackGeometry Sample() => new(
        [new TrackPoint(0, 1, 2), new TrackPoint(5, 3, float.NaN), new TrackPoint(10, 5, 6)],
        [new EdgePoint(0, 1), new EdgePoint(float.NaN, float.NaN), new EdgePoint(4, 5)],
        [new EdgePoint(2, 3), new EdgePoint(float.NaN, float.NaN), new EdgePoint(6, 7)],
        15, TrackGeometrySource.Laps);

    [Fact]
    public void Geometry_roundtrips_through_the_codec()
    {
        var g = Sample();

        var back = TrackGeometryCodec.Decode(TrackGeometryCodec.Encode(g), 15, TrackGeometrySource.Laps);

        Assert.NotNull(back);
        Assert.Equal(g.Line, back!.Line);   // record struct equality: NaN == NaN for float fields
        Assert.Equal(g.Left, back.Left);
        Assert.Equal(g.Right, back.Right);
        Assert.Equal(15, back.Length);
    }

    [Fact]
    public void Blob_of_the_wrong_size_gives_null()
    {
        var blob = TrackGeometryCodec.Encode(Sample());

        Assert.Null(TrackGeometryCodec.Decode(blob[..^4], 15, TrackGeometrySource.Laps));
        Assert.Null(TrackGeometryCodec.Decode([], 15, TrackGeometrySource.Laps));
    }
}
