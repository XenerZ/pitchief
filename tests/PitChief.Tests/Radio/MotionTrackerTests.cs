using PitChief.Telemetry.Radio;

namespace PitChief.Tests.Radio;

public sealed class MotionTrackerTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Drives along +Z at <paramref name="speed"/> m/s, a sample every 33 ms, for <paramref name="seconds"/>.</summary>
    private static MotionSample? Straight(MotionTracker tracker, double seconds, double speed = 30, double startZ = 0, double startT = 0)
    {
        MotionSample? last = null;
        for (var t = 0.0; t <= seconds + 1e-9; t += 0.033)
            last = tracker.Update(0, startZ + speed * t, speed, At.AddSeconds(startT + t));
        return last;
    }

    [Fact]
    public void Heading_follows_a_straight_run()
    {
        var tracker = new MotionTracker();
        Assert.Null(tracker.Update(0, 0, 30, At));

        var sample = Straight(tracker, 0.5);

        Assert.NotNull(sample);
        Assert.Equal(0, sample!.HeadingX, 3);
        Assert.Equal(1, sample.HeadingZ, 3);
        Assert.False(sample.Teleported);
    }

    [Fact]
    public void Lateral_g_on_a_circle()
    {
        var tracker = new MotionTracker();
        const double r = 100, v = 25;
        MotionSample? sample = null;
        for (var t = 0.0; t < 3; t += 0.033)
        {
            var a = v * t / r;
            sample = tracker.Update(r * Math.Cos(a), r * Math.Sin(a), v, At.AddSeconds(t));
        }

        Assert.Equal(v * v / r / 9.81, sample!.LateralG, 0.64 * 0.05);
        Assert.False(sample.Calm);
    }

    [Fact]
    public void Calm_after_one_second_straight()
    {
        var tracker = new MotionTracker();

        Assert.False(Straight(tracker, 0.9)!.Calm);
        // Curvature needs three points 2 m apart (~0.2 s at 30 m/s): calm from then on, after 1 s.
        Assert.True(Straight(tracker, 0.35, startZ: 30 * 0.9 + 1, startT: 0.95)!.Calm);
    }

    [Fact]
    public void A_jump_of_more_than_50_m_resets()
    {
        var tracker = new MotionTracker();
        Straight(tracker, 2);

        var jump = tracker.Update(500, 500, 0, At.AddSeconds(2.1));

        Assert.NotNull(jump);
        Assert.True(jump!.Teleported);
        Assert.Null(tracker.Update(500, 500.5, 10, At.AddSeconds(2.2)));
        Assert.False(tracker.Update(500, 503, 10, At.AddSeconds(2.4))!.Calm);
    }
}
