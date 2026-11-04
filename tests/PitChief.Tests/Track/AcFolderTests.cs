using PitChief.Telemetry.Track;

namespace PitChief.Tests.Track;

public sealed class AcFolderTests
{
    private static Func<string, bool> Dirs(params string[] existing)
        => p => existing.Any(e => string.Equals(Path.GetFullPath(e), Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Configured_folder_wins_when_it_has_tracks()
    {
        var found = AcFolder.Find(@"D:\Games\ac", () => @"C:\Steam", Dirs(@"D:\Games\ac\content\tracks", @"C:\Steam\steamapps\common\assettocorsa\content\tracks"), _ => null);

        Assert.Equal(@"D:\Games\ac", found);
    }

    [Fact]
    public void Steam_libraries_are_searched_when_nothing_is_configured()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0"
                {
                    "path"		"C:\Program Files (x86)\Steam"
                }
                "1"
                {
                    "path"		"F:\Steam"
                }
            }
            """;
        var found = AcFolder.Find(@"D:\nothing", () => @"C:\Program Files (x86)\Steam",
            Dirs(@"F:\Steam\steamapps\common\assettocorsa\content\tracks"),
            p => p.EndsWith("libraryfolders.vdf", StringComparison.OrdinalIgnoreCase) ? vdf : null);

        Assert.Equal(@"F:\Steam\steamapps\common\assettocorsa", found);
    }

    [Fact]
    public void Missing_ac_gives_null()
        => Assert.Null(AcFolder.Find(null, () => null, _ => false, _ => null));
}
