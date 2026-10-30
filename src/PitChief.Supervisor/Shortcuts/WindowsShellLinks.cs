using System.Runtime.InteropServices;

namespace PitChief.Supervisor.Shortcuts;

/// <summary>Real <see cref="IShellLinks"/> backed by the COM <c>WScript.Shell</c> object.</summary>
public sealed class WindowsShellLinks : IShellLinks
{
    public void Create(string lnkPath, string targetPath, string? arguments, string? iconPath)
    {
        object? shell = null;
        object? link = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell")
                       ?? throw new InvalidOperationException("WScript.Shell is not available.");
            shell = Activator.CreateInstance(type) ?? throw new InvalidOperationException("WScript.Shell could not be created.");

            dynamic dynamicShell = shell;
            link = dynamicShell.CreateShortcut(lnkPath);
            dynamic dynamicLink = link!;
            dynamicLink.TargetPath = targetPath;
            if (Path.GetDirectoryName(targetPath) is { Length: > 0 } workingDirectory)
                dynamicLink.WorkingDirectory = workingDirectory;
            if (!string.IsNullOrEmpty(arguments)) dynamicLink.Arguments = arguments;
            if (!string.IsNullOrEmpty(iconPath)) dynamicLink.IconLocation = iconPath;
            dynamicLink.Save();
        }
        finally
        {
            if (link is not null) Marshal.FinalReleaseComObject(link);
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
    }

    public string? ReadTarget(string lnkPath)
    {
        object? shell = null;
        object? link = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return null;

            shell = Activator.CreateInstance(type);
            if (shell is null) return null;

            dynamic dynamicShell = shell;
            link = dynamicShell.CreateShortcut(lnkPath);
            string? target = ((dynamic)link).TargetPath;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return null;
        }
        finally
        {
            if (link is not null) Marshal.FinalReleaseComObject(link);
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
    }
}
