using PitChief.SimHub;

namespace PitChief.Tests.SimHub;

public sealed class SimHubRateDetectorTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 2, 21, 0, 0, TimeSpan.Zero);

    private static SimHubRateDetector Feed(params double[] intervalsMs)
    {
        var d = new SimHubRateDetector();
        var t = Start;
        d.Observe(t);
        foreach (var ms in intervalsMs)
        {
            t = t.AddMilliseconds(ms);
            d.Observe(t);
        }

        return d;
    }

    [Fact]
    public void Ten_hz_packets_give_10() => Assert.Equal(10, Feed([.. Enumerable.Repeat(100.0, 30)]).Hz);

    [Fact]
    public void Sixty_hz_snaps_to_60() => Assert.Equal(60, Feed([.. Enumerable.Range(0, 60).Select(i => i % 3 == 0 ? 16.0 : 17.0)]).Hz);

    [Fact]
    public void Odd_rate_is_rounded_not_snapped() => Assert.Equal(40, Feed([.. Enumerable.Repeat(25.0, 60)]).Hz);

    [Fact]
    public void Unknown_before_three_packets() => Assert.Null(Feed(100).Hz);

    [Fact]
    public void Repeated_packet_time_is_a_duplicate()
    {
        var d = new SimHubRateDetector();
        Assert.True(d.Observe(Start));
        Assert.False(d.Observe(Start));
        Assert.True(d.Observe(Start.AddMilliseconds(100)));
    }

    [Fact]
    public void Long_gap_never_breaks_the_rate()
    {
        // Review C1: a pause (menu, SimHub closed) gave a 0.2 Hz median, rounded to 0.
        var d = Feed([.. Enumerable.Repeat(100.0, 30), 5000]);
        Assert.Equal(10, d.Hz);

        var t = Start.AddMilliseconds(30 * 100 + 5000);
        for (var i = 1; i <= 30; i++) d.Observe(t.AddMilliseconds(i * 100));
        Assert.Equal(10, d.Hz);
    }

    [Fact]
    public void Rate_follows_a_change_within_two_seconds()
    {
        var d = Feed([.. Enumerable.Repeat(100.0, 30), .. Enumerable.Repeat(1000.0 / 60, 150)]);
        Assert.Equal(60, d.Hz);
    }
}
