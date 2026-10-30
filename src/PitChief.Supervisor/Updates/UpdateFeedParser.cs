using System.Globalization;
using System.Xml.Linq;

namespace PitChief.Supervisor.Updates;

/// <summary>Parses CrewChief's <c>auto_update_data.xml</c> feed (root element <c>&lt;item&gt;</c>).</summary>
public static class UpdateFeedParser
{
    /// <exception cref="System.Xml.XmlException">The text is not well-formed XML.</exception>
    /// <exception cref="FormatException">A required element is missing or malformed.</exception>
    public static UpdateInfo Parse(string xml)
    {
        var root = XDocument.Parse(xml.Trim()).Root
            ?? throw new FormatException("Update feed has no root element.");

        var versionText = Text(root, "version") ?? throw new FormatException("Update feed has no <version>.");
        if (!Version.TryParse(versionText, out var version))
            throw new FormatException($"Update feed version '{versionText}' is not a valid version.");

        var urlText = Text(root, "url") ?? throw new FormatException("Update feed has no <url>.");
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var msiUrl))
            throw new FormatException($"Update feed url '{urlText}' is not an absolute URI.");

        var changelogText = Text(root, "changelog");
        Uri? changelog = changelogText is not null && Uri.TryCreate(changelogText, UriKind.Absolute, out var parsed)
            ? parsed
            : null;

        return new UpdateInfo(version, msiUrl, changelog, Text(root, "title") ?? string.Empty, SoundPackVersion(root));
    }

    private static string? Text(XElement parent, string name)
    {
        var value = parent.Element(name)?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static int? SoundPackVersion(XElement root)
    {
        var latest = root.Elements("sounds")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("language"), "en", StringComparison.Ordinal))
            ?.Element("voice-messages")
            ?.Attribute("latest-version")
            ?.Value.Trim();

        return int.TryParse(latest, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;
    }
}
