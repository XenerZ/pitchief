namespace PitChief.Voice;

/// <summary>The source list a voice pack is generated from: one phrase per line, <c>id&lt;TAB&gt;text</c>, UTF-8.</summary>
public static class PhraseList
{
    public static IReadOnlyList<(string Id, string Text)> Read(string path)
    {
        var result = new List<(string, string)>();
        foreach (var line in File.ReadAllLines(path))
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab <= 0) continue;
            result.Add((line[..tab].Trim(), line[(tab + 1)..].Trim()));
        }

        return result;
    }
}
