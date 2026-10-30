using PitChief.Core;

namespace PitChief.Tests.Core;

public sealed class AppPathsTests
{
    [Fact]
    public void Folders_are_under_appdata_pitchief()
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PitChief");

        Assert.Equal(data, AppPaths.DataFolder);
        Assert.Equal(Path.Combine(data, "logs"), AppPaths.LogsFolder);
        Assert.Equal(Path.Combine(data, "backups"), AppPaths.BackupsFolder);
        Assert.Equal(Path.Combine(data, "recordings"), AppPaths.RecordingsFolder);
        Assert.Equal(Path.Combine(data, "pitchief.json"), AppPaths.SettingsFile);
    }
}
