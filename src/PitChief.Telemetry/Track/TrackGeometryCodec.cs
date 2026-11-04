using System.Buffers.Binary;

namespace PitChief.Telemetry.Track;

/// <summary>A track corridor saved in the database (spec §4.3, schema v4).</summary>
public sealed record TrackModel(double Length, TrackGeometry Corridor, int LapsUsed, DateTimeOffset UpdatedAt);

/// <summary>
/// <see cref="TrackGeometry"/> as a blob, float32 little-endian like the lap paths: <c>int n</c>, n × (distance, x, z),
/// n × (x, z) left edge, n × (x, z) right edge.
/// </summary>
public static class TrackGeometryCodec
{
    public static byte[] Encode(TrackGeometry g)
    {
        var n = g.Line.Count;
        var bytes = new byte[4 + n * 7 * 4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, n);
        var o = 4;
        void Put(float v) { BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(o), v); o += 4; }
        foreach (var p in g.Line) { Put(p.Distance); Put(p.X); Put(p.Z); }
        foreach (var p in g.Left) { Put(p.X); Put(p.Z); }
        foreach (var p in g.Right) { Put(p.X); Put(p.Z); }
        return bytes;
    }

    /// <summary>Null when the blob's size does not match its point count.</summary>
    public static TrackGeometry? Decode(ReadOnlySpan<byte> blob, double length, TrackGeometrySource source)
    {
        if (blob.Length < 4) return null;
        var n = BinaryPrimitives.ReadInt32LittleEndian(blob);
        if (n < 0 || blob.Length != 4 + (long)n * 7 * 4) return null;
        var o = 4;
        float Get(ReadOnlySpan<byte> b) { var v = BinaryPrimitives.ReadSingleLittleEndian(b[o..]); o += 4; return v; }
        var line = new TrackPoint[n];
        var left = new EdgePoint[n];
        var right = new EdgePoint[n];
        for (var i = 0; i < n; i++) line[i] = new TrackPoint(Get(blob), Get(blob), Get(blob));
        for (var i = 0; i < n; i++) left[i] = new EdgePoint(Get(blob), Get(blob));
        for (var i = 0; i < n; i++) right[i] = new EdgePoint(Get(blob), Get(blob));
        return new TrackGeometry(line, left, right, length, source);
    }
}
