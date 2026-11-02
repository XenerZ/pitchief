using System.Globalization;
using PitChief.Core;

namespace PitChief.Settings;

/// <summary>Timestamped backup copies of a file, the newest <see cref="Keep"/> kept per folder.</summary>
internal static class BackupFiles
{
    public const int Keep = 10;

    private const string StampFormat = "yyyyMMdd-HHmmss-fff";

    /// <summary>Copies <paramref name="sourcePath"/> into <paramref name="folder"/>; null when there is no source file.</summary>
    public static string? Create(string sourcePath, string folder, IClock clock)
    {
        if (!File.Exists(sourcePath)) return null;

        Directory.CreateDirectory(folder);
        var stamp = clock.UtcNow.UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture);

        // Byte-exact copy via a temp file in the same folder, so a backup is never half-written.
        var temp = Path.Combine(folder, stamp + "." + Guid.NewGuid().ToString("N") + ".tmp");
        File.Copy(sourcePath, temp);
        string? target = null;
        try
        {
            // Two writes in one millisecond (both launch steps write the profile) get "<stamp>-1", "<stamp>-2", ...;
            // an existing backup, e.g. the one of the file as it was before PitChief, is never overwritten.
            for (var counter = 0; target is null; counter++)
            {
                var candidate = Path.Combine(folder, (counter == 0 ? stamp : $"{stamp}-{counter}") + ".json");
                if (File.Exists(candidate)) continue;

                try
                {
                    File.Move(temp, candidate, overwrite: false);
                    target = candidate;
                }
                catch (IOException) when (File.Exists(candidate))
                {
                    // Taken between the check and the move; try the next name.
                }
            }
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }

        foreach (var file in Ordered(folder).SkipLast(Keep).ToList()) File.Delete(file);
        return target;
    }

    /// <summary>The newest backup in <paramref name="folder"/>, or null.</summary>
    public static string? Latest(string folder) => Directory.Exists(folder) ? Ordered(folder).LastOrDefault() : null;

    /// <summary>Oldest first: by time stamp, then by the same-millisecond counter ("<c>-N</c>" suffix, none = 0).</summary>
    private static IEnumerable<string> Ordered(string folder)
        => Directory.EnumerateFiles(folder, "*.json")
            .OrderBy(f => SortKey(f).Stamp, StringComparer.Ordinal)
            .ThenBy(f => SortKey(f).Counter);

    private static (string Stamp, int Counter) SortKey(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        return name.Length > StampFormat.Length
               && name[StampFormat.Length] == '-'
               && int.TryParse(name.AsSpan(StampFormat.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var counter)
            ? (name[..StampFormat.Length], counter)
            : (name, 0);
    }
}
