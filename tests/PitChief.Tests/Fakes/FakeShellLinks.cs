using PitChief.Supervisor.Shortcuts;

namespace PitChief.Tests.Fakes;

/// <summary>In-memory <see cref="IShellLinks"/>: <see cref="Create"/> writes an empty placeholder file so folder scans find it.</summary>
public sealed class FakeShellLinks : IShellLinks
{
    public Dictionary<string, string> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>When set, <see cref="Create"/> throws it (e.g. the shell refused to save the link).</summary>
    public Exception? CreateException { get; set; }

    public void Create(string lnkPath, string targetPath, string? arguments, string? iconPath)
    {
        if (CreateException is not null) throw CreateException;
        File.WriteAllText(lnkPath, string.Empty);
        Targets[lnkPath] = targetPath;
    }

    public string? ReadTarget(string lnkPath) => Targets.GetValueOrDefault(lnkPath);
}
