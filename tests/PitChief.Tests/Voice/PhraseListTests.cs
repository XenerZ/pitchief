using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>The phrase lists in <c>assets/voice</c> (the sources the voice packs are generated from).</summary>
public sealed class PhraseListTests
{
    internal static string RepoFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PitChief.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("PitChief.sln not found above the test folder");
    }

    private static string ListPath(string language) => Path.Combine(RepoFolder(), "assets", "voice", $"phrases.{language}.txt");

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_required_phrase_is_in_both_lists(string language)
    {
        var list = PhraseList.Read(ListPath(language));

        var ids = list.Select(p => p.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(list, p => Assert.False(string.IsNullOrWhiteSpace(p.Text), p.Id));
        Assert.All(PhraseCatalog.RequiredIds(), id => Assert.Contains(id, ids));
    }

    [Fact]
    public void Polish_numbers_agree_with_seconds()
    {
        var list = PhraseList.Read(ListPath("pl")).ToDictionary(p => p.Id, p => p.Text);

        Assert.Equal("dwadzieścia dwie", list["num_22"]);
        Assert.Equal("jeden przecinek dwa", list["gap_1_2"]);
        Assert.Equal("pozycja trzecia", list["pos_3"]);
        Assert.Equal("zero pięć", list["lt_s_05"]);
    }

    [Fact]
    public void Read_skips_blank_lines_and_trims_the_text()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "a\t lewa \n\nb\tprawa\r\n");
            Assert.Equal([("a", "lewa"), ("b", "prawa")], PhraseList.Read(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
