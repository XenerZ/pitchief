namespace PitChief.Supervisor;

/// <summary>Reads the end of CrewChief's newest debug log, for error reports.</summary>
public static class LogTail
{
    /// <summary>
    /// The last <paramref name="lines"/> lines of the most recently written file in <paramref name="folder"/>.
    /// Empty when the folder is missing, has no files or cannot be read.
    /// </summary>
    public static IReadOnlyList<string> FromNewestFile(string folder, int lines = 20)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lines);
        if (lines == 0) return [];

        try
        {
            var directory = new DirectoryInfo(folder);
            if (!directory.Exists) return [];

            var newest = directory.EnumerateFiles()
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault();
            if (newest is null) return [];

            // CrewChief keeps its log open for writing while it runs.
            using var stream = new FileStream(
                newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);

            var tail = new Queue<string>(lines);
            while (reader.ReadLine() is { } line)
            {
                if (tail.Count == lines) tail.Dequeue();
                tail.Enqueue(line);
            }

            return tail.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // a log tail is best effort and must never break error reporting
        }
    }
}
