using PitChief.Supervisor.Installation;

namespace PitChief.Tests.Supervisor;

public sealed class CrewChiefLocatorTests : IDisposable
{
    private static readonly Version DefaultVersion = new(4, 19, 4, 8);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-locator-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string MakeInstall(string name, bool withExe = true)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        if (withExe) File.WriteAllText(Path.Combine(folder, "CrewChiefV4.exe"), "dummy");
        return folder;
    }

    private static CrewChiefLocator Locator(FakeSources sources, Version? version = null)
        => new(sources, _ => version ?? DefaultVersion, @"C:\Docs\CrewChiefV4");

    [Fact]
    public void Configured_folder_wins_over_registry_and_shortcuts()
    {
        var configured = MakeInstall("configured");
        var registry = MakeInstall("registry");
        var shortcut = MakeInstall("shortcut");
        var sources = new FakeSources(configured, registry, Path.Combine(shortcut, "CrewChiefV4.exe"));

        var install = Locator(sources).TryLocate();

        Assert.NotNull(install);
        Assert.Equal(configured, install.Folder);
    }

    [Fact]
    public void Falls_back_to_registry_then_shortcut()
    {
        var registry = MakeInstall("registry");
        var shortcut = MakeInstall("shortcut");
        var shortcutExe = Path.Combine(shortcut, "CrewChiefV4.exe");

        var fromRegistry = Locator(new FakeSources(null, registry, shortcutExe)).TryLocate();
        var fromShortcut = Locator(new FakeSources(null, null, shortcutExe)).TryLocate();

        Assert.Equal(registry, fromRegistry?.Folder);
        Assert.Equal(shortcut, fromShortcut?.Folder);
    }

    [Fact]
    public void Skips_candidates_without_CrewChiefV4_exe()
    {
        var emptyRegistryFolder = MakeInstall("registry", withExe: false);
        var shortcut = MakeInstall("shortcut");
        var sources = new FakeSources(null, emptyRegistryFolder, Path.Combine(shortcut, "CrewChiefV4.exe"));

        var install = Locator(sources).TryLocate();

        Assert.Equal(shortcut, install?.Folder);
    }

    [Fact]
    public void Returns_null_when_nothing_found()
    {
        var sources = new FakeSources(null, null);

        Assert.Null(Locator(sources).TryLocate());
        Assert.Null(Locator(sources).TryFromFolder(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void Reads_version_from_exe()
    {
        var folder = MakeInstall("configured");

        var install = Locator(new FakeSources(folder, null), new Version(4, 19, 4, 8)).TryLocate();

        Assert.NotNull(install);
        Assert.Equal(new Version(4, 19, 4, 8), install.Version);
        Assert.Equal(new PitChief.Core.CrewChiefPaths(folder, @"C:\Docs\CrewChiefV4"), install.Paths);
    }

    [Fact]
    public void Trailing_backslash_in_registry_value_is_normalised()
    {
        var registry = MakeInstall("registry");

        var install = Locator(new FakeSources(null, registry + @"\")).TryLocate();

        Assert.Equal(registry, install?.Folder);
    }

    [Fact]
    public void Skips_candidates_whose_version_cannot_be_read()
    {
        var folder = MakeInstall("configured");
        var locator = new CrewChiefLocator(new FakeSources(folder, null), _ => null, @"C:\Docs");

        Assert.Null(locator.TryLocate());
    }

    private sealed class FakeSources(string? configured, string? registry, params string[] shortcutTargets) : IInstallSources
    {
        public string? ConfiguredFolder() => configured;
        public string? RegistryInstallLocation() => registry;
        public IEnumerable<string> StartMenuShortcutTargets() => shortcutTargets;
    }
}
