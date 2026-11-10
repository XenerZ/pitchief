using System.Xml.Linq;

namespace PitChief.Tests.Voice;

/// <summary>
/// The Host must copy each pack to <c>voice/&lt;language&gt;/</c> next to PitChief.exe (where RadioService looks). With one
/// <c>LinkBase="voice"</c> the language folder was dropped and both packs collided in <c>voice/</c> (final review).
/// </summary>
public sealed class HostVoiceLayoutTests
{
    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Each_pack_is_linked_into_its_language_folder(string language)
    {
        var csproj = XDocument.Load(Path.Combine(PhraseListTests.RepoFolder(), "src", "PitChief.Host", "PitChief.Host.csproj"));
        var items = csproj.Descendants("None")
            .Where(n => ((string?)n.Attribute("Include") ?? "").Contains($@"assets\voice\{language}\", StringComparison.Ordinal))
            .ToList();

        var item = Assert.Single(items);
        Assert.Equal($@"..\..\assets\voice\{language}\**", (string?)item.Attribute("Include"));
        Assert.Equal($@"voice\{language}", (string?)item.Attribute("LinkBase"));
    }
}
