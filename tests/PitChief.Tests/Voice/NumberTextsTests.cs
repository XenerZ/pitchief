using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>The texts of the number clips (gaps, seconds, lap times; Polish positions), from which the packs are made.</summary>
public sealed class NumberTextsTests
{
    private static Dictionary<string, string> Texts(string language) => NumberTexts.For(language).ToDictionary(t => t.Id, t => t.Text);

    [Theory]
    [InlineData("gap_1_2", "jeden przecinek dwa")]
    [InlineData("gap_0_5", "zero przecinek pięć")]
    [InlineData("num_22", "dwadzieścia dwie")]
    [InlineData("num_21", "dwadzieścia jeden")]
    [InlineData("num_60", "sześćdziesiąt")]
    [InlineData("unit_s_many", "sekund")]
    [InlineData("position/p3", "pozycja trzecia")]
    [InlineData("position/p21", "pozycja dwudziesta pierwsza")]
    [InlineData("position/p56", "pozycja pięćdziesiąta szósta")]
    [InlineData("lt_m_1", "jeden")]
    [InlineData("lt_s_05", "zero pięć")]
    [InlineData("lt_s_22", "dwadzieścia dwa")]
    [InlineData("lt_t_4", "i cztery")]
    public void Polish_texts(string id, string text) => Assert.Equal(text, Texts("pl")[id]);

    [Theory]
    [InlineData("gap_1_2", "one point two")]
    [InlineData("num_22", "twenty-two")]
    [InlineData("unit_s_one", "second")]
    [InlineData("lt_s_00", "oh-oh")]
    [InlineData("lt_s_07", "oh seven")]
    [InlineData("lt_t_4", "point four")]
    public void English_texts(string id, string text) => Assert.Equal(text, Texts("en")[id]);

    [Fact]
    public void English_positions_come_from_crewchief_not_from_here()
    {
        Assert.DoesNotContain(NumberTexts.For("en"), t => t.Id.StartsWith("position/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_number_clip_has_a_text(string language)
    {
        var ids = Texts(language).Keys.ToHashSet();
        var numbers = PhraseCatalog.RequiredIds().Where(id => !PitChief.Core.Radio.PhraseIds.All.Contains(id));
        if (language == "en") numbers = numbers.Where(id => !id.StartsWith("position/", StringComparison.Ordinal));

        Assert.All(numbers, id => Assert.Contains(id, ids));
    }
}
