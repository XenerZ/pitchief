using System.Xml.Linq;

namespace PitChief.Settings.Schema;

/// <summary>Reads the default values of CrewChief's settings from <c>CrewChiefV4.exe.config</c>.</summary>
public static class ExeConfigReader
{
    /// <summary>Setting name → raw <c>&lt;value&gt;</c> text (empty for <c>&lt;value /&gt;</c>).</summary>
    /// <exception cref="FileNotFoundException">There is no such file.</exception>
    public static IReadOnlyDictionary<string, string> ReadDefaults(string exeConfigPath)
    {
        ArgumentNullException.ThrowIfNull(exeConfigPath);
        if (!File.Exists(exeConfigPath)) throw new FileNotFoundException("CrewChief's exe.config was not found.", exeConfigPath);

        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var setting in XDocument.Load(exeConfigPath).Descendants("setting"))
        {
            if (setting.Attribute("name")?.Value is not { Length: > 0 } name) continue;
            defaults[name] = setting.Element("value")?.Value ?? string.Empty;
        }

        return defaults;
    }
}
