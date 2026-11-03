using PitChief.Telemetry.Field;

namespace PitChief.Tests.Field;

public sealed class FieldPathCodecTests
{
    [Fact]
    public void Field_path_codec_round_trips_nan()
    {
        var path = new[]
        {
            new FieldSample(0f, 0f, 1.5f, -2.25f, 40f),
            new FieldSample(12.5f, 0.4f, float.NaN, float.NaN, float.NaN),
            new FieldSample(2395.5f, 62.441f, -100f, 300f, 55.5f),
        };

        var back = FieldPathCodec.Decode(FieldPathCodec.Encode(path));

        Assert.Equal(3, back.Count);
        Assert.Equal(path[0], back[0]);
        Assert.Equal(path[2], back[2]);
        Assert.True(float.IsNaN(back[1].X) && float.IsNaN(back[1].Z) && float.IsNaN(back[1].SpeedMs));
        Assert.Equal(12.5f, back[1].Distance);
        Assert.Empty(FieldPathCodec.Decode(FieldPathCodec.Encode([])));
        Assert.Throws<InvalidDataException>(() => FieldPathCodec.Decode(new byte[7]));
    }
}
