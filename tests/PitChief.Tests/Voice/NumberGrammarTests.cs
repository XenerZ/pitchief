using PitChief.Core.Radio;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

public sealed class NumberGrammarTests
{
    [Theory]
    [InlineData(1.0, "pl", "gap_1_0,unit_s_few")]
    [InlineData(0.04, "pl", "gap_0_1,unit_s_few")]
    [InlineData(9.96, "pl", "num_10,unit_s_many")]
    [InlineData(12.0, "pl", "num_12,unit_s_many")]
    [InlineData(22.0, "pl", "num_22,unit_s_few")]
    [InlineData(25.4, "pl", "num_25,unit_s_many")]
    [InlineData(21.0, "pl", "num_21,unit_s_many")]
    [InlineData(12.0, "en", "num_12,unit_s_few")]
    [InlineData(75.0, "pl", "")]
    public void Seconds_pick_the_right_clips(double value, string language, string expected)
    {
        Assert.Equal(expected, string.Join(',', NumberGrammar.Clips(new Seconds(value), language)));
    }

    [Fact]
    public void Lap_time_is_minutes_seconds_and_tenths()
    {
        Assert.Equal(["lt_m_1", "lt_s_23", "lt_t_4"], NumberGrammar.Clips(new LapTime(83.44), "pl"));
        Assert.Equal(["lt_m_1", "lt_s_00", "lt_t_0"], NumberGrammar.Clips(new LapTime(59.96), "pl"));
        Assert.Equal(["lt_s_45", "lt_t_0"], NumberGrammar.Clips(new LapTime(45.0), "pl"));
        Assert.Empty(NumberGrammar.Clips(new LapTime(600), "pl"));
    }

    [Fact]
    public void Positions_beyond_fifty_six_are_not_spoken()
    {
        Assert.Equal(["position/p3"], NumberGrammar.Clips(new Ordinal(3), "pl"));
        Assert.Empty(NumberGrammar.Clips(new Ordinal(57), "pl"));
        Assert.Empty(NumberGrammar.Clips(new Ordinal(0), "pl"));
    }

    [Fact]
    public void A_phrase_is_its_own_clip()
    {
        Assert.Equal(["spotter/car_left"], NumberGrammar.Clips(new Phrase(PhraseIds.SpotLeft), "pl"));
    }

    [Fact]
    public void The_catalog_covers_every_number_the_grammar_can_say()
    {
        var required = PhraseCatalog.RequiredIds().ToHashSet();

        for (var t = 0.0; t <= 60; t += 0.05)
            Assert.All(NumberGrammar.Clips(new Seconds(t), "pl").Concat(NumberGrammar.Clips(new Seconds(t), "en")), id => Assert.Contains(id, required));
        for (var lap = 20.0; lap < 600; lap += 0.37)
            Assert.All(NumberGrammar.Clips(new LapTime(lap), "pl"), id => Assert.Contains(id, required));
        for (var p = 1; p <= 56; p++) Assert.Contains($"position/p{p}", required);
        Assert.All(PhraseIds.All, id => Assert.Contains(id, required));
    }
}
