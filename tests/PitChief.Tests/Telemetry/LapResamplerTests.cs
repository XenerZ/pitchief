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
    public void Even_sparse_sampling_is_full_coverage()
    {
        // 10 Hz at 300 km/h is a sample every ~8 m, sparser than the 11.6 m bins on a short track: still a whole lap.
        var (_, coverage) = LapResampler.Resample(Every(40, 5800), 5800);

        Assert.Equal(1.0, coverage, 2);
    }

    [Fact]
    public void Repeated_positions_do_not_make_a_lap_look_holed()
    {
        // Review 2 m4: LMU repeats the position on every other packet; 300 km/h at 10 Hz on a 2.4 km track.
        var samples = new List<LapSample>();
        for (var i = 0; i * 8.3 < 2400; i++)
        {
            var d = (i / 2) * 16.6;
            samples.Add(new LapSample(d, i * 0.1, 83, 1, 0, 6, null, d, 0, false));
        }

        var (_, coverage) = LapResampler.Resample(samples, 2400);

        Assert.True(coverage > 0.95, $"coverage {coverage:P0}");
    }

    [Fact]
    public void A_stop_on_track_is_not_an_outage()
    {
        // Step 0, AC lap 3: after a crash the car rolled back and set off again; data kept coming (10 Hz), so the lap is
        // whole, although by distance the times of the three passes interleave.
        var samples = new List<LapSample>();
        var t = 0.0;
        void At(double d) { samples.Add(new LapSample(d, t, 20, 0, 0, 1, null, d, 0, false)); t += 0.1; }
        for (var d = 0.0; d <= 3000; d += 10) At(d);
        for (var d = 2995.0; d >= 2900; d -= 5) At(d);
        for (var d = 2902.0; d < 5800; d += 10) At(d);

        var (_, coverage) = LapResampler.Resample(samples, 5800);

        Assert.True(coverage > 0.95, $"coverage {coverage:P0}");
    }

    [Fact]
    public void Coverage_is_the_lap_without_its_holes()
    {
        var samples = Every(10, 5800).Where(s => s.Distance is < 1500 or > 3500).ToList();   // 2 km without data

        var (_, coverage) = LapResampler.Resample(samples, 5800);

        Assert.Equal(1 - 2010.0 / 5800, coverage, 2);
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
        Assert.Equal(0, coverage);   // two samples 5.8 km apart are not a lap
    }

    [Fact]
    public void Speed_is_converted_to_kmh()
    {
        var (points, _) = LapResampler.Resample(new List<LapSample> { S(0, 0, speed: 50), S(5800, 100, speed: 50) }, 5800);

        Assert.Equal(180f, points[10].SpeedKmh, 3);
    }
}
