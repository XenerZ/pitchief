using PitChief.Core;

namespace PitChief.Tests.Core;

public sealed class CrewChiefPathsTests
{
    [Fact]
    public void Paths_are_derived_from_documents_folder()
    {
        var paths = new CrewChiefPaths(@"E:\GRY\CrewChief", @"C:\Docs\CrewChiefV4");

        Assert.Equal(@"C:\Docs\CrewChiefV4\mqtt_telemetry.json", paths.MqttConfigPath);
        Assert.Equal(@"C:\Docs\CrewChiefV4\Profiles", paths.ProfilesFolder);
        Assert.Equal(@"C:\Docs\CrewChiefV4\Profiles\ControllerData", paths.ControllerDataFolder);
        Assert.Equal(@"C:\Docs\CrewChiefV4\Sounds\sound_pack_version_info.txt", paths.SoundPackVersionPath);
        Assert.Equal(@"E:\GRY\CrewChief\CrewChiefV4.exe", paths.ExePath);
        Assert.Equal(@"C:\Docs\CrewChiefV4\DebugLogs", paths.DebugLogsFolder);
    }

    [Fact]
    public void DefaultDocumentsFolder_is_CrewChiefV4_under_MyDocuments()
        => Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CrewChiefV4"),
            CrewChiefPaths.DefaultDocumentsFolder());
}
