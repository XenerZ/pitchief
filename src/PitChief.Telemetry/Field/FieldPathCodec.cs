using System.Buffers.Binary;

namespace PitChief.Telemetry.Field;

/// <summary>Packs a rival's path as 5 little-endian float32 channels per sample (NaN bit patterns preserved).</summary>
public static class FieldPathCodec
{
    private const int SampleSize = 5 * sizeof(float);

    public static byte[] Encode(IReadOnlyList<FieldSample> path)
    {
        var blob = new byte[path.Count * SampleSize];
        var span = blob.AsSpan();
        for (var i = 0; i < path.Count; i++)
        {
            var p = path[i];
            var o = i * SampleSize;
            Write(span, o + 0, p.Distance);
            Write(span, o + 4, p.Time);
            Write(span, o + 8, p.X);
            Write(span, o + 12, p.Z);
            Write(span, o + 16, p.SpeedMs);
        }
        return blob;
    }

    public static IReadOnlyList<FieldSample> Decode(ReadOnlySpan<byte> blob)
    {
        if (blob.Length % SampleSize != 0)
            throw new InvalidDataException($"Field path blob must be a multiple of {SampleSize} bytes, got {blob.Length}.");

        var list = new FieldSample[blob.Length / SampleSize];
        for (var i = 0; i < list.Length; i++)
        {
            var o = i * SampleSize;
            list[i] = new FieldSample(Read(blob, o + 0), Read(blob, o + 4), Read(blob, o + 8), Read(blob, o + 12), Read(blob, o + 16));
        }
        return list;
    }

    private static void Write(Span<byte> span, int offset, float value)
        => BinaryPrimitives.WriteInt32LittleEndian(span[offset..], BitConverter.SingleToInt32Bits(value));

    private static float Read(ReadOnlySpan<byte> span, int offset)
        => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span[offset..]));
}
