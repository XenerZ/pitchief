using System.Text;

namespace PitChief.Voice;

/// <summary>
/// CrewChief's message catalogue (MIT, Britton IT Ltd): every <c>sounds/voice/&lt;category&gt;/&lt;message&gt;</c>
/// folder with a <c>subtitles.csv</c> is a message, its id the folder path (<c>fuel/one_lap_fuel</c>), its texts the
/// distinct subtitles (CrewChief's variants). PitChief's voice packs follow this catalogue.
/// </summary>
public static class CrewChiefCatalog
{
    public const string SubtitlesFile = "subtitles.csv";

    /// <summary>The categories PitChief takes (no rally co-driver, corner names, rants or alternative voices).</summary>
    public static IReadOnlySet<string> Categories { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "acknowledge", "conditions", "damage_reporting", "engine_monitor", "flags", "frozen_order", "fuel", "incidents",
        "lap_counter", "lap_times", "mandatory_pit_stops", "multiclass", "opponents", "overtaking_aids",
        "pearls_of_wisdom", "penalties", "position", "push_now", "race_time", "radio_check", "spotter", "strategy",
        "timings", "tyre_monitor", "watched_opponents",
    };

    /// <summary>(id, text) for every message of <see cref="Categories"/> under <paramref name="voiceFolder"/>, sorted by id.</summary>
    public static IReadOnlyList<(string Id, string Text)> Read(string voiceFolder)
    {
        var result = new List<(string, string)>();
        foreach (var file in Directory.EnumerateFiles(voiceFolder, SubtitlesFile, SearchOption.AllDirectories))
        {
            var id = Path.GetRelativePath(voiceFolder, Path.GetDirectoryName(file)!).Replace('\\', '/');
            if (!Categories.Contains(id.Split('/')[0]) || !id.Contains('/', StringComparison.Ordinal)) continue;

            var texts = new List<string>();
            foreach (var line in Lines(file))
            {
                if (Text(line) is { Length: > 0 } text && !texts.Contains(text)) texts.Add(text);
            }

            result.AddRange(texts.Select(t => (id, t)));
        }

        return [.. result.OrderBy(r => r.Item1, StringComparer.Ordinal)];
    }

    // UTF-8 when the file is valid UTF-8, else the Windows code page CrewChief saved some files in.
    private static string[] Lines(string file)
    {
        var bytes = File.ReadAllBytes(file);
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            text = Encoding.GetEncoding(1252).GetString(bytes);
        }

        return text.TrimStart((char)0xFEFF).Split([(char)13, (char)10], StringSplitOptions.RemoveEmptyEntries);
    }

    // "1.wav,text" or "1.wav,\"text, with \"\"quotes\"\"\"".
    private static string? Text(string line)
    {
        var comma = line.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0) return null;
        var rest = line[(comma + 1)..].Trim();
        if (rest.Length < 2 || rest[0] != '"') return rest;

        var text = new StringBuilder();
        for (var i = 1; i < rest.Length; i++)
        {
            if (rest[i] == '"')
            {
                if (i + 1 < rest.Length && rest[i + 1] == '"')
                {
                    text.Append('"');
                    i++;
                    continue;
                }

                break;
            }

            text.Append(rest[i]);
        }

        return text.ToString().Trim();
    }
}
