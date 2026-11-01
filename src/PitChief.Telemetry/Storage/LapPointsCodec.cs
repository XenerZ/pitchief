using System.Buffers.Binary;
using PitChief.Telemetry.Laps;

namespace PitChief.Telemetry.Storage;

/// <summary>Packs 500 points x 9 channels as little-endian float32 (NaN bit patterns preserved).</summary>
public static class LapPointsCodec
{
    private const int Channels = 9;
    private const int Size = RecordedLap.PointCount * Channels * sizeof(float);

    public static byte[] Encode(IReadOnlyList<LapPoint> points)
    {
        if (points.Count != RecordedLap.PointCount)
            throw new ArgumentException($"A lap must have {RecordedLap.PointCount} points, got {points.Count}.", nameof(points));

        var blob = new byte[Size];
        var span = blob.AsSpan();
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            var o = i * Channels * sizeof(float);
            Write(span, o + 0, p.Distance);
            Write(span, o + 4, p.Time);
            Write(span, o + 8, p.SpeedKmh);
            Write(span, o + 12, p.Throttle);
            Write(span, o + 16, p.Brake);
            Write(span, o + 20, p.Gear);
            Write(span, o + 24, p.Steering);
            Write(span, o + 28, p.X);
            Write(span, o + 32, p.Z);
        }
        return blob;
    }

    public static IReadOnlyList<LapPoint> Decode(ReadOnlySpan<byte> blob)
    {
        if (blob.Length != Size)
            throw new InvalidDataException($"Lap blob must be {Size} bytes, got {blob.Length}.");

        var list = new LapPoint[RecordedLap.PointCount];
        for (var i = 0; i < list.Length; i++)
        {
            var o = i * Channels * sizeof(float);
            list[i] = new LapPoint(
                Read(blob, o + 0), Read(blob, o + 4), Read(blob, o + 8), Read(blob, o + 12), Read(blob, o + 16),
                Read(blob, o + 20), Read(blob, o + 24), Read(blob, o + 28), Read(blob, o + 32));
        }
        return list;
    }

    private static void Write(Span<byte> span, int offset, float value)
        => BinaryPrimitives.WriteInt32LittleEndian(span[offset..], BitConverter.SingleToInt32Bits(value));

    private static float Read(ReadOnlySpan<byte> span, int offset)
        => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span[offset..]));
}
