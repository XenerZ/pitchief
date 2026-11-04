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
        Assert.Equal(list.Count, list.Distinct().Count()); // an id may repeat (variants), a line may not
        Assert.All(list, p => Assert.False(string.IsNullOrWhiteSpace(p.Text), p.Id));
        Assert.All(PhraseCatalog.RequiredIds(), id => Assert.Contains(id, ids));
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Every_pack_matches_its_list(string language)
    {
        // The committed packs hold every variant of the ids the radio's rules say (PhraseCatalog), from the lists.
        var folder = Path.Combine(RepoFolder(), "assets", "voice", language);
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, PhrasePack.ManifestFile)))!["phrases"]!.AsArray();
        var list = PhraseList.Read(ListPath(language)).ToHashSet();

        var recorded = manifest.Select(p => ((string)p!["id"]!, (string)p["text"]!)).ToList();
        Assert.All(manifest, p => Assert.True(new FileInfo(Path.Combine(folder, (string)p!["file"]!)).Length > 44, (string)p!["file"]!));
        Assert.All(recorded, r => Assert.Contains(r, list));
        var required = PhraseCatalog.RequiredIds().ToHashSet();
        Assert.Equal(list.Where(l => required.Contains(l.Id)).OrderBy(l => l.Id).ThenBy(l => l.Text), recorded.OrderBy(r => r.Item1).ThenBy(r => r.Item2));
    }

    [Fact]
    public void Every_crewchief_message_has_a_polish_text()
    {
        var polish = PhraseList.Read(ListPath("pl")).Select(p => p.Id).ToHashSet();
        var messages = PhraseList.Read(ListPath("en")).Select(p => p.Id).Where(id => id.Contains('/')).Distinct().ToList();

        Assert.True(messages.Count > 1000, $"{messages.Count} messages");
        Assert.All(messages, id => Assert.Contains(id, polish));
    }

    [Fact]
    public void Polish_numbers_agree_with_seconds()
    {
        var list = PhraseList.Read(ListPath("pl")).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First().Text);

        Assert.Equal("dwadzieścia dwie", list["num_22"]);
        Assert.Equal("jeden przecinek dwa", list["gap_1_2"]);
        Assert.Equal("pozycja trzecia", list["position/p3"]);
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
