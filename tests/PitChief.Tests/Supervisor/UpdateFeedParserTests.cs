using System.Xml;
using PitChief.Supervisor.Updates;

namespace PitChief.Tests.Supervisor;

public sealed class UpdateFeedParserTests
{
    private static string Fixture()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Updates", "auto_update_data.xml"));

    [Fact]
    public void Parses_version_msi_url_changelog_and_sound_pack_version()
    {
        var info = UpdateFeedParser.Parse(Fixture());

        Assert.Equal(new Version(4, 19, 5, 8), info.Version);
        Assert.EndsWith("CrewChiefV4-4.19.5.8.msi", info.MsiUrl.AbsoluteUri);
        Assert.EndsWith("change_log_for_auto_updated.html", info.ChangelogUrl!.AbsoluteUri);
        Assert.Equal("Crew Chief 4.19.5.8 updated 19 October 2026", info.Title);
        Assert.Equal(203, info.LatestSoundPackVersion);
    }

    [Fact]
    public void Trims_whitespace_and_ignores_non_english_sound_packs()
    {
        const string xml = """
            <item>
              <version>
                4.20.0.1
              </version>
              <title> Title </title>
              <url>  https://example.test/CrewChiefV4-4.20.0.1.msi
              </url>
              <sounds language="fr"><voice-messages latest-version="999"/></sounds>
              <sounds language="en"><voice-messages latest-version=" 7 "/></sounds>
            </item>
            """;

        var info = UpdateFeedParser.Parse(xml);

        Assert.Equal(new Version(4, 20, 0, 1), info.Version);
        Assert.Equal("https://example.test/CrewChiefV4-4.20.0.1.msi", info.MsiUrl.AbsoluteUri);
        Assert.Null(info.ChangelogUrl);
        Assert.Equal("Title", info.Title);
        Assert.Equal(7, info.LatestSoundPackVersion);
    }

    [Fact]
    public void Sound_pack_version_is_null_when_feed_has_no_english_sounds()
    {
        var info = UpdateFeedParser.Parse("<item><version>4.1.0.0</version><url>https://example.test/a.msi</url></item>");

        Assert.Null(info.LatestSoundPackVersion);
    }

    [Fact]
    public void Throws_on_malformed_xml_or_missing_required_elements()
    {
        Assert.ThrowsAny<XmlException>(() => UpdateFeedParser.Parse("<html>not a feed"));
        Assert.Throws<FormatException>(() => UpdateFeedParser.Parse("<item><url>https://example.test/a.msi</url></item>"));
        Assert.Throws<FormatException>(() => UpdateFeedParser.Parse("<item><version>4.1.0.0</version></item>"));
        Assert.Throws<FormatException>(() => UpdateFeedParser.Parse("<item><version>abc</version><url>https://example.test/a.msi</url></item>"));
    }
}
