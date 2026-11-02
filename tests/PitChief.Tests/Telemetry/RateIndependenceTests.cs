using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Telemetry;

/// <summary>
/// SimHub Free updates at 10 Hz, a licence at 60 Hz (step 0): laps are resampled to 500 points by distance and corners
/// need a 20 km/h dip, so the analysis must not depend on how densely the lap was sampled.
/// </summary>
public sealed class RateIndependenceTests
{
    private static async Task<RecordedLap> BestLapAsync(int keepEvery)
    {
        var (laps, _) = await SimHubRecording.ReplayAsync(SimHubRecording.Ac, keepEvery);
        return laps.Where(l => !l.Pit && l.Coverage >= 0.85).OrderBy(l => l.LapTimeSeconds).First();
    }

    [Fact]
    public async Task Same_corners_at_10_and_5_hz()
    {
        var dense = await BestLapAsync(1);    // 10 Hz as recorded
        var sparse = await BestLapAsync(2);   // the same drive at 5 Hz

        var a = CornerDetector.Detect(dense.Points);
        var b = CornerDetector.Detect(sparse.Points);

        Assert.Equal(a.Count, b.Count);
        for (var i = 0; i < a.Count; i++)
            Assert.InRange(sparse.Points[b[i].ApexIndex].Distance, dense.Points[a[i].ApexIndex].Distance - 25, dense.Points[a[i].ApexIndex].Distance + 25);
        Assert.Equal(dense.LapTimeSeconds, sparse.LapTimeSeconds, 3);
    }

    [Fact]
    public void No_phantom_corners_from_sparse_samples()
    {
        // 1 km straight at ~250 km/h sampled every 7 m (10 Hz) with +-2 km/h noise, plus 4.8 km at constant speed.
        const double length = 5800;
        var random = new Random(7);
        var samples = new List<LapSample>();
        for (var d = 0.0; d < length; d += 7)
        {
            var kmh = 250 + (random.NextDouble() * 4 - 2);
            samples.Add(new LapSample(d, d / (250 / 3.6), kmh / 3.6, 1, 0, 6, null, d, 0, false));
        }

        var (points, _) = LapResampler.Resample(samples, length);

        Assert.Empty(CornerDetector.Detect(points));
    }
}
