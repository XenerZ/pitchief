using System.ComponentModel;
using System.Diagnostics;

namespace PitChief.Supervisor.Shortcuts;

/// <summary>
/// Creates PitChief shortcuts and finds/removes CrewChief's so the user launches PitChief instead.
/// Removal goes through <c>deleteElevated</c> because the MSI shortcut lives under %ProgramData% (admin only).
/// </summary>
public sealed class ShortcutManager(
    IShellLinks links,
    IReadOnlyList<string> searchFolders,
    Func<IReadOnlyList<string>, Task<bool>> deleteElevated)
{
    private const string CrewChiefExe = "CrewChiefV4.exe";
    private const string PitChiefShortcutName = "PitChief.lnk";
    private const int ErrorCancelled = 1223; // ERROR_CANCELLED: the user declined the UAC prompt

    /// <summary>Common Start Menu, user Start Menu, user Desktop and Public Desktop.</summary>
    public static IReadOnlyList<string> DefaultSearchFolders() =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Start Menu\Programs"),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
    ];

    /// <summary>Production elevated delete: <c>cmd.exe /c del</c> via a UAC prompt. Returns false when the user declines.</summary>
    public static Func<IReadOnlyList<string>, Task<bool>> ElevatedCmdDelete() => async paths =>
    {
        if (paths.Count == 0) return true;

        var startInfo = new ProcessStartInfo("cmd.exe")
        {
            Arguments = "/c del /f /q " + string.Join(' ', paths.Select(p => $"\"{p}\"")),
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return false;
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode == 0 && paths.All(p => !File.Exists(p));
        }
        catch (Win32Exception e) when (e.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
    };

    public void CreatePitChiefShortcuts(string pitChiefExe, string desktopFolder, string startMenuFolder)
    {
        foreach (var folder in new[] { desktopFolder, startMenuFolder })
        {
            Directory.CreateDirectory(folder);
            links.Create(Path.Combine(folder, PitChiefShortcutName), pitChiefExe, null, pitChiefExe);
        }
    }

    public IReadOnlyList<string> FindCrewChiefShortcuts()
    {
        var found = new List<string>();
        foreach (var folder in searchFolders)
        {
            if (!Directory.Exists(folder)) continue;

            List<string> shortcuts;
            try
            {
                shortcuts = Directory.EnumerateFiles(folder, "*.lnk", new EnumerationOptions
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
                var target = links.ReadTarget(shortcut);
                if (target is not null && string.Equals(Path.GetFileName(target), CrewChiefExe, StringComparison.OrdinalIgnoreCase))
                    found.Add(shortcut);
            }
        }

        return found;
    }

    public async Task<bool> RemoveCrewChiefShortcutsAsync()
    {
        var shortcuts = FindCrewChiefShortcuts();
        if (shortcuts.Count == 0) return true;
        return await deleteElevated(shortcuts).ConfigureAwait(false);
    }
}
