using Microsoft.Extensions.Logging;

namespace PitChief.Telemetry.Track;

/// <summary>
/// Assetto Corsa's AI line file <c>content/tracks/&lt;track&gt;/&lt;layout&gt;/ai/fast_lane.ai</c> (spec §4.3a): version 7;
/// header <c>int version, int count, int lapTime, int sampleCount</c>; <c>count</c> × <c>(float x, y, z, float length,
/// int id)</c>; <c>int extraCount</c> × 18 floats (extra[5] / extra[6] = track width to either side). Coordinates are
/// the game's world coordinates, the same as SimHub's. The AI speeds in the file are not used (not a lap time).
/// </summary>
public static class AcTrackData
{
    public const int SupportedVersion = 7;
    private const int PointBytes = 20;
    private const int ExtraFloats = 18;

    /// <summary>The line and edges; null (and a log entry) when the file is missing, of another version or cut short.</summary>
    public static TrackGeometry? Read(string path, ILogger? logger = null)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var r = new BinaryReader(File.OpenRead(path));
            var length = r.BaseStream.Length;
            if (length < 16) return Fail("too short");
            var version = r.ReadInt32();
            if (version != SupportedVersion) return Fail($"version {version}");
            var count = r.ReadInt32();
            r.ReadInt32();
            r.ReadInt32();
            if (count < 2 || length < 16 + (long)count * PointBytes + 4) return Fail("cut short in the points");

            var xs = new float[count];
            var zs = new float[count];
            var ds = new float[count];
            for (var i = 0; i < count; i++)
            {
                xs[i] = r.ReadSingle();
                r.ReadSingle();
                zs[i] = r.ReadSingle();
                ds[i] = r.ReadSingle();
                r.ReadInt32();
            }

            var extras = r.ReadInt32();
            if (extras != count || r.BaseStream.Length - r.BaseStream.Position < (long)count * ExtraFloats * 4) return Fail("cut short in the widths");
            var left = new float[count];
            var right = new float[count];
            for (var i = 0; i < count; i++)
            {
                for (var k = 0; k < ExtraFloats; k++)
                {
                    var v = r.ReadSingle();
                    if (k == 5) left[i] = v;
                    else if (k == 6) right[i] = v;
                }
            }

            var line = new TrackPoint[count];
            var leftEdge = new EdgePoint[count];
            var rightEdge = new EdgePoint[count];
            for (var i = 0; i < count; i++)
            {
                line[i] = new TrackPoint(ds[i], xs[i], zs[i]);
                var next = (i + 1) % count;
                var (tx, tz) = (xs[next] - xs[i], zs[next] - zs[i]);
                var t = Math.Sqrt(tx * tx + tz * tz);
                if (t < 1e-6)
                {
                    leftEdge[i] = rightEdge[i] = new EdgePoint(float.NaN, float.NaN);
                    continue;
                }
                var (nx, nz) = (-tz / t, tx / t);
                rightEdge[i] = new EdgePoint((float)(xs[i] + nx * right[i]), (float)(zs[i] + nz * right[i]));
                leftEdge[i] = new EdgePoint((float)(xs[i] - nx * left[i]), (float)(zs[i] - nz * left[i]));
            }
            return new TrackGeometry(line, leftEdge, rightEdge, ds[^1], TrackGeometrySource.GameFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail(e.Message);
        }

        TrackGeometry? Fail(string why)
        {
            logger?.LogWarning("AC track file {Path} not used: {Reason}", path, why);
            return null;
        }
    }

    /// <summary>
    /// The track's <c>fast_lane.ai</c> under an AC folder: the id (e.g. <c>ks_monza66-junior</c>, older sessions
    /// <c>ks_monza66:junior</c>) is split into track and layout at each <c>-</c> / <c>:</c>, shortest track first, until
    /// <c>content/tracks/&lt;track&gt;/&lt;layout&gt;/ai/fast_lane.ai</c> exists; else <c>content/tracks/&lt;id&gt;/ai/fast_lane.ai</c>.
    /// </summary>
    public static string? FindFastLane(string acFolder, string trackId)
    {
        if (string.IsNullOrWhiteSpace(acFolder) || string.IsNullOrWhiteSpace(trackId)) return null;
        var tracks = Path.Combine(acFolder, "content", "tracks");
        for (var i = 1; i < trackId.Length - 1; i++)
        {
            if (trackId[i] is not ('-' or ':')) continue;
            var candidate = Path.Combine(tracks, trackId[..i], trackId[(i + 1)..], "ai", "fast_lane.ai");
            if (File.Exists(candidate)) return candidate;
        }
        var plain = Path.Combine(tracks, trackId, "ai", "fast_lane.ai");
        return File.Exists(plain) ? plain : null;
    }
}
