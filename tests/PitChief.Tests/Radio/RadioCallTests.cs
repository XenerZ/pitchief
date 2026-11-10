using PitChief.Core.Radio;

namespace PitChief.Tests.Radio;

public sealed class RadioCallTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    private static RadioCall Gap(double seconds, DateTimeOffset at, RadioPriority priority = RadioPriority.Normal)
        => new([new Phrase(PhraseIds.EngGapAhead), new Seconds(seconds)], priority, at);

    [Fact]
    public void Calls_with_the_same_parts_have_the_same_key()
    {
        Assert.Equal(Gap(1.2, At).Key, Gap(1.2, At.AddSeconds(3)).Key);
    }

    [Fact]
    public void Gap_values_differ_in_the_key()
    {
        Assert.NotEqual(Gap(1.2, At).Key, Gap(1.3, At).Key);
    }

    [Fact]
    public void Expiry_follows_the_priority()
    {
        Assert.Equal(At.AddSeconds(1), Gap(1, At, RadioPriority.Spotter).ExpiresAt);
        Assert.Equal(At.AddSeconds(15), Gap(1, At, RadioPriority.Urgent).ExpiresAt);
        Assert.Equal(At.AddSeconds(8), Gap(1, At, RadioPriority.Normal).ExpiresAt);
    }

    [Fact]
    public void All_lists_every_phrase_id()
    {
        Assert.Contains("spotter/car_left", PhraseIds.All);
        Assert.Contains("fuel/one_lap_fuel", PhraseIds.All);
        Assert.Equal(PhraseIds.All.Count, PhraseIds.All.Distinct().Count());
    }
}
