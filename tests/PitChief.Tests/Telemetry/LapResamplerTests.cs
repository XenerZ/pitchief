using PitChief.Telemetry.Laps;

namespace PitChief.Tests.Telemetry;

public class LapResamplerTests
{
    private static LapSample S(double distance, double time, double? speed = 50, int? gear = 3) =>
        new(distance, time, speed, 0.5, 0.0, gear, 0.1, distance * 2, distance * 3, false);

    private static List<LapSample> Every(double step, double length, double lapTime = 100) =>
        Enumerable.Range(0, (int)(length / step) + 1)
            .Select(i => i * step)
            .Where(d => d <= length)
            .Select(d => S(d, d / length * lapTime))
            .ToList();

    [Fact]
    public void Resample_produces_500_points_evenly_spaced()
    {
        var (points, _) = LapResampler.Resample(Every(10, 5800), 5800);

        Assert.Equal(RecordedLap.PointCount, points.Count);
        for (var i = 0; i < points.Count; i++)
            Assert.Equal(i * 5800.0 / 500, points[i].Distance, 3);
    }

    [Fact]
    public void Resample_interpolates_time_linearly()
    {
        var samples = new List<LapSample> { S(0, 0), S(5800, 116) };

        var (points, _) = LapResampler.Resample(samples, 5800);

        Assert.Equal(0f, points[0].Time, 3);
        Assert.Equal(58f, points[250].Time, 2);
        Assert.Equal(249 * 11.6 * 116 / 5800, points[249].Time, 2);
    }

    [Fact]
    public void Coverage_counts_bins_with_a_real_sample()
    {
        var (_, coverage) = LapResampler.Resample(Every(40, 5800), 5800);

        Assert.Equal(0.29, coverage, 2);
    }

    [Fact]
    public void Missing_channels_become_NaN()
    {
        var samples = new List<LapSample>
        {
            new(0, 0, null, null, null, null, null, null, null, false),
            new(5800, 100, null, null, null, null, null, null, null, false),
        };

        var (points, coverage) = LapResampler.Resample(samples, 5800);

        Assert.All(points, p =>
        {
            Assert.False(float.IsNaN(p.Time));
            Assert.True(float.IsNaN(p.SpeedKmh));
            Assert.True(float.IsNaN(p.Throttle));
            Assert.True(float.IsNaN(p.Brake));
            Assert.True(float.IsNaN(p.Gear));
            Assert.True(float.IsNaN(p.Steering));
            Assert.True(float.IsNaN(p.X));
            Assert.True(float.IsNaN(p.Z));
        });
        Assert.True(coverage > 0);
    }

    [Fact]
    public void Speed_is_converted_to_kmh()
    {
        var (points, _) = LapResampler.Resample(new List<LapSample> { S(0, 0, speed: 50), S(5800, 100, speed: 50) }, 5800);

        Assert.Equal(180f, points[10].SpeedKmh, 3);
    }
}
