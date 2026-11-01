using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;

namespace PitChief.Tests.Telemetry;

public class LapPointsCodecTests
{
    [Fact]
    public void Codec_roundtrips_500_points_including_NaN()
    {
        var points = Enumerable.Range(0, 500)
            .Select(i => new LapPoint(i * 10f, i * 0.2f, 100 + i % 7, float.NaN, i % 2 == 0 ? float.NaN : 0.5f, 3, -0.25f, i, -i))
            .ToList();

        var blob = LapPointsCodec.Encode(points);
        var back = LapPointsCodec.Decode(blob);

        Assert.Equal(500 * 9 * 4, blob.Length);
        Assert.Equal(500, back.Count);
        for (var i = 0; i < 500; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(points[i].Throttle), BitConverter.SingleToInt32Bits(back[i].Throttle));
            Assert.Equal(BitConverter.SingleToInt32Bits(points[i].Brake), BitConverter.SingleToInt32Bits(back[i].Brake));
            Assert.Equal(points[i].Distance, back[i].Distance);
            Assert.Equal(points[i].Z, back[i].Z);
        }
    }

    [Fact]
    public void Encoding_is_little_endian_float32_in_channel_order()
    {
        var points = Enumerable.Repeat(new LapPoint(1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f), 500).ToList();
        var blob = LapPointsCodec.Encode(points);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x80, 0x3F }, blob.Take(4));
        Assert.Equal(new byte[] { 0x00, 0x00, 0x10, 0x41 }, blob.Skip(8 * 4).Take(4)); // 9f = Z
    }

    [Fact]
    public void Wrong_sizes_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => LapPointsCodec.Encode(new List<LapPoint>()));
        Assert.Throws<InvalidDataException>(() => LapPointsCodec.Decode(new byte[10]));
    }
}
