using PitChief.Supervisor.Shortcuts;

namespace PitChief.Tests.Supervisor;

public sealed class ShortcutManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly WindowsShellLinks _links = new();
    private readonly List<IReadOnlyList<string>> _deleteCalls = [];
    private bool _deleteResult = true;

    private string Folder(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private ShortcutManager Manager(params string[] searchFolders) =>
        new(_links, searchFolders, paths =>
        {
            _deleteCalls.Add(paths);
            return Task.FromResult(_deleteResult);
        });

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Finds_shortcuts_targeting_CrewChiefV4_exe_only()
    {
        var programs = Folder("Programs");
        var nested = Path.Combine(programs, "Crew Chief", "Sub");
        Directory.CreateDirectory(nested);
        var desktop = Folder("Desktop");

        var direct = Path.Combine(programs, "CrewChiefV4.lnk");
        var inSubfolder = Path.Combine(nested, "Crew Chief V4.lnk");
        var otherCase = Path.Combine(desktop, "cc.lnk");
        _links.Create(direct, @"E:\GRY\CrewChief\CrewChiefV4.exe", null, null);
        _links.Create(inSubfolder, @"E:\GRY\CrewChief\CrewChiefV4.exe", null, null);
        _links.Create(otherCase, @"E:\GRY\CrewChief\crewchiefv4.EXE", null, null);
        _links.Create(Path.Combine(programs, "Notepad.lnk"), @"C:\Windows\notepad.exe", null, null);
        _links.Create(Path.Combine(desktop, "Other.lnk"), @"E:\GRY\CrewChief\CrewChiefV4.exe.config", null, null);
        _links.Create(Path.Combine(desktop, "Similar.lnk"), @"E:\Tools\NotCrewChiefV4.exe", null, null);

        var found = Manager(programs, desktop, Path.Combine(_root, "Missing")).FindCrewChiefShortcuts();

        Assert.Equal(
            new[] { direct, inSubfolder, otherCase }.Order(StringComparer.OrdinalIgnoreCase),
            found.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void Creates_PitChief_shortcuts_in_both_folders()
    {
        var desktop = Path.Combine(_root, "NewDesktop");
        var startMenu = Path.Combine(_root, "NewStartMenu", "Programs");
        var exe = @"C:\Apps\PitChief\PitChief.exe";

        Manager().CreatePitChiefShortcuts(exe, desktop, startMenu);

        foreach (var folder in new[] { desktop, startMenu })
        {
            var lnk = Path.Combine(folder, "PitChief.lnk");
            Assert.True(File.Exists(lnk), lnk);
            Assert.Equal(exe, _links.ReadTarget(lnk));
        }
    }

    [Fact]
    public void Creating_PitChief_shortcuts_overwrites_an_existing_one()
    {
        var desktop = Folder("Desktop");
        var startMenu = Folder("StartMenu");
        var manager = Manager();
        manager.CreatePitChiefShortcuts(@"C:\Old\PitChief.exe", desktop, startMenu);

        manager.CreatePitChiefShortcuts(@"C:\New\PitChief.exe", desktop, startMenu);

        Assert.Equal(@"C:\New\PitChief.exe", _links.ReadTarget(Path.Combine(desktop, "PitChief.lnk")));
        Assert.Equal(@"C:\New\PitChief.exe", _links.ReadTarget(Path.Combine(startMenu, "PitChief.lnk")));
    }

    [Fact]
    public async Task Remove_uses_elevated_delete_for_found_shortcuts()
    {
        var programs = Folder("Programs");
        var desktop = Folder("Desktop");
        var a = Path.Combine(programs, "CrewChiefV4.lnk");
        var b = Path.Combine(desktop, "Crew Chief.lnk");
        _links.Create(a, @"E:\GRY\CrewChief\CrewChiefV4.exe", null, null);
        _links.Create(b, @"E:\GRY\CrewChief\CrewChiefV4.exe", null, null);
        _links.Create(Path.Combine(desktop, "PitChief.lnk"), @"C:\Apps\PitChief\PitChief.exe", null, null);

        var result = await Manager(programs, desktop).RemoveCrewChiefShortcutsAsync();

        Assert.True(result);
        var call = Assert.Single(_deleteCalls);
        Assert.Equal(
            new[] { a, b }.Order(StringComparer.OrdinalIgnoreCase),
            call.Order(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Remove_returns_false_when_user_declines_elevation()
    {
        var programs = Folder("Programs");
        _links.Create(Path.Combine(programs, "CrewChiefV4.lnk"), @"E:\GRY\CrewChief\CrewChiefV4.exe", null, null);
        _deleteResult = false;

        var result = await Manager(programs).RemoveCrewChiefShortcutsAsync();

        Assert.False(result);
        Assert.Single(_deleteCalls);
    }

    [Fact]
    public async Task Remove_without_shortcuts_succeeds_without_elevation()
    {
        var programs = Folder("Programs");
        _links.Create(Path.Combine(programs, "Notepad.lnk"), @"C:\Windows\notepad.exe", null, null);

        var result = await Manager(programs).RemoveCrewChiefShortcutsAsync();

        Assert.True(result);
        Assert.Empty(_deleteCalls);
    }

    [Fact]
    public void DefaultSearchFolders_cover_start_menus_and_desktops()
    {
        var folders = ShortcutManager.DefaultSearchFolders();

        Assert.Equal(4, folders.Count);
        Assert.Contains(folders, f => f.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), StringComparison.OrdinalIgnoreCase)
                                      && f.EndsWith(@"Start Menu\Programs", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(folders, f => f.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), StringComparison.OrdinalIgnoreCase)
                                      && f.EndsWith(@"Start Menu\Programs", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), folders);
        Assert.Contains(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), folders);
    }
}
