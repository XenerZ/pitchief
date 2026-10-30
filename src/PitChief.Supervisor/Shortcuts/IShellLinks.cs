namespace PitChief.Supervisor.Shortcuts;

/// <summary>Creates and reads Windows <c>.lnk</c> shortcut files.</summary>
public interface IShellLinks
{
    /// <summary>Creates (or overwrites) the shortcut at <paramref name="lnkPath"/>; the parent folder must exist.</summary>
    void Create(string lnkPath, string targetPath, string? arguments, string? iconPath);

    /// <summary>Returns the shortcut's target path, or null when it is empty or the shortcut cannot be read.</summary>
    string? ReadTarget(string lnkPath);
}
