using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PitChief.Core;

namespace PitChief.Supervisor.Installation;

/// <summary>Real <see cref="IInstallSources"/>: PitChief settings, the 32-bit registry view and Start Menu shortcuts.</summary>
public sealed class WindowsInstallSources(AppSettingsStore settings) : IInstallSources
{
    // Equivalent to HKLM\SOFTWARE\WOW6432Node\Britton IT Ltd\InstalledProducts\CrewChiefV4 (32-bit installer on 64-bit Windows).
    private const string RegistrySubKey = @"SOFTWARE\Britton IT Ltd\InstalledProducts\CrewChiefV4";
    private const string ExeName = "CrewChiefV4.exe";

    public string? ConfiguredFolder() => settings.Load().CrewChiefFolder;

    public string? RegistryInstallLocation()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
            using var key = baseKey.OpenSubKey(RegistrySubKey);
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public IEnumerable<string> StartMenuShortcutTargets()
    {
        var roots = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
        };

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;

            IEnumerable<string> shortcuts;
            try
            {
                shortcuts = Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                }).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var shortcut in shortcuts)
            {
                var target = ReadShortcutTarget(shortcut);
                if (target is not null && target.EndsWith(ExeName, StringComparison.OrdinalIgnoreCase))
                    yield return target;
            }
        }
    }

    private static string? ReadShortcutTarget(string shortcutPath)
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
            link = dynamicShell.CreateShortcut(shortcutPath);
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

    /// <summary>
    /// Default exe version reader. CrewChiefV4.exe is a managed assembly whose <c>FileVersion</c> resource is a placeholder
    /// ("1.0.0.0") while the assembly version carries the real one (e.g. 4.19.4.8), so the assembly version is preferred
    /// and <c>FileVersion</c> is the fallback for non-managed or unreadable binaries. Returns null when neither parses.
    /// </summary>
    public static Version? ReadExeVersion(string exePath)
    {
        try
        {
            return AssemblyName.GetAssemblyName(exePath).Version ?? ReadFileVersion(exePath);
        }
        catch (Exception e) when (e is BadImageFormatException or FileLoadException)
        {
            return ReadFileVersion(exePath);
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Version? ReadFileVersion(string exePath)
    {
        try
        {
            var text = FileVersionInfo.GetVersionInfo(exePath).FileVersion;
            return Version.TryParse(text, out var version) ? version : null;
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
