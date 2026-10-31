using System.Text.Json.Nodes;
using PitChief.Bridge.Config;
using PitChief.Core;

namespace PitChief.Tests.Bridge;

public sealed class MqttConfigWriterTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));

    private readonly CrewChiefPaths _paths;
    private readonly string _backups;

    public MqttConfigWriterTests()
    {
        _paths = new CrewChiefPaths(Path.Combine(_root, "install"), Path.Combine(_root, "Documents", "CrewChiefV4"));
        _backups = Path.Combine(_root, "backups");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private MqttConfigWriter NewWriter() => new(_paths, _backups);

    private string OriginalBackup => Path.Combine(_backups, "mqtt_telemetry.original.json");

    private string AbsentMarker => Path.Combine(_backups, "mqtt_telemetry.original.absent");

    private void PlaceOriginal(string contents)
    {
        Directory.CreateDirectory(_paths.DocumentsFolder);
        File.WriteAllText(_paths.MqttConfigPath, contents);
    }

    [Fact]
    public void Writes_localhost_config_with_given_port_and_all_channels()
    {
        NewWriter().Write(1884);

        var root = JsonNode.Parse(File.ReadAllText(_paths.MqttConfigPath))!.AsObject();
        Assert.Equal("127.0.0.1", root["Server"]!.GetValue<string>());
        Assert.Equal("crewchief", root["Topic"]!.GetValue<string>());
        Assert.Equal("", root["Login"]!.GetValue<string>());
        Assert.Equal("", root["Password"]!.GetValue<string>());
        Assert.Equal(1884, root["Port"]!.GetValue<int>());
        Assert.Equal(0, root["UpdateRateLimit"]!.GetValue<int>());
        Assert.Equal("/coach", root["SubscribeTopic"]!.GetValue<string>());
        Assert.False(root["UseTLS"]!.GetValue<bool>());
        Assert.False(root["AllowSoundDownload"]!.GetValue<bool>());
        Assert.False(root["DebugResponse"]!.GetValue<bool>());

        var channels = root["Channels"]!.AsArray();
        Assert.Equal(TelemetryChannels.All.Count, channels.Count);
        for (var i = 0; i < channels.Count; i++)
        {
            Assert.Equal(TelemetryChannels.All[i].CrewChiefField, channels[i]!["CrewChiefField"]!.GetValue<string>());
            Assert.Equal(TelemetryChannels.All[i].TelemetryField, channels[i]!["TelemetryField"]!.GetValue<string>());
        }
    }

    [Fact]
    public void Written_json_is_indented_and_leaves_no_temp_files()
    {
        NewWriter().Write(1883);

        Assert.Contains(Environment.NewLine, File.ReadAllText(_paths.MqttConfigPath));
        Assert.Empty(Directory.EnumerateFiles(_paths.DocumentsFolder, "*.tmp"));
    }

    [Fact]
    public void Backs_up_original_only_once()
    {
        PlaceOriginal("{ \"Server\": \"telemetry.b4mad.racing\" }");
        var writer = NewWriter();

        writer.Write(1883);
        writer.Write(1884);

        Assert.Equal("{ \"Server\": \"telemetry.b4mad.racing\" }", File.ReadAllText(OriginalBackup));
        Assert.Single(Directory.EnumerateFiles(_backups));
        Assert.Equal(1884, JsonNode.Parse(File.ReadAllText(_paths.MqttConfigPath))!["Port"]!.GetValue<int>());
    }

    [Fact]
    public void Backs_up_only_once_across_writer_instances()
    {
        PlaceOriginal("original");
        NewWriter().Write(1883);

        NewWriter().Write(1883);

        Assert.Equal("original", File.ReadAllText(OriginalBackup));
    }

    [Fact]
    public void RestoreOriginal_puts_back_backed_up_file()
    {
        PlaceOriginal("{ \"Server\": \"telemetry.b4mad.racing\" }");
        var writer = NewWriter();
        writer.Write(1883);

        writer.RestoreOriginal();

        Assert.Equal("{ \"Server\": \"telemetry.b4mad.racing\" }", File.ReadAllText(_paths.MqttConfigPath));
    }

    [Fact]
    public void When_no_original_existed_it_is_recorded_and_restore_deletes_the_written_file()
    {
        var writer = NewWriter();

        writer.Write(1883);
        writer.Write(1884);

        Assert.True(File.Exists(AbsentMarker));
        Assert.False(File.Exists(OriginalBackup));
        Assert.True(File.Exists(_paths.MqttConfigPath));

        writer.RestoreOriginal();

        Assert.False(File.Exists(_paths.MqttConfigPath));
    }

    [Fact]
    public void RestoreOriginal_without_any_earlier_write_changes_nothing()
    {
        PlaceOriginal("user file");

        NewWriter().RestoreOriginal();

        Assert.Equal("user file", File.ReadAllText(_paths.MqttConfigPath));
    }

    [Fact]
    public void Backup_is_taken_again_after_restore()
    {
        PlaceOriginal("first");
        var writer = NewWriter();
        writer.Write(1883);
        writer.RestoreOriginal();
        File.WriteAllText(_paths.MqttConfigPath, "edited by user");

        writer.Write(1883);
        writer.RestoreOriginal();

        Assert.Equal("edited by user", File.ReadAllText(_paths.MqttConfigPath));
    }

    [Fact]
    public void Channel_telemetry_names_are_unique()
    {
        var names = TelemetryChannels.All.Select(c => c.TelemetryField).ToList();
        var fields = TelemetryChannels.All.Select(c => c.CrewChiefField).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(fields.Count, fields.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Channels_are_the_contract_for_the_telemetry_parser()
    {
        var expected = new Dictionary<string, string>
        {
            // The default channels of the mqtt_telemetry.json shipped with CrewChief.
            ["ControlData.ClutchPedal"] = "Clutch",
            ["ControlData.BrakePedal"] = "Brake",
            ["ControlData.ThrottlePedal"] = "Throttle",
            ["ControlData.HandBrake"] = "Handbrake",
            ["ControlData.SteeringWheelAngle"] = "SteeringAngle",
            ["EngineData.EngineRpm"] = "Rpms",
            ["TransmissionData.Gear"] = "Gear",
            ["PositionAndMotionData.CarSpeed"] = "SpeedMs",
            ["PositionAndMotionData.DistanceRoundTrack"] = "DistanceRoundTrack",
            ["PositionAndMotionData.WorldPosition[0]"] = "WorldPosition_x",
            ["PositionAndMotionData.WorldPosition[1]"] = "WorldPosition_y",
            ["PositionAndMotionData.WorldPosition[2]"] = "WorldPosition_z",
            ["SessionData.LapCount"] = "CurrentLap",
            ["SessionData.LapTimeCurrent"] = "CurrentLapTime",
            ["SessionData.LapTimePrevious"] = "LapTimePrevious",
            ["SessionData.CurrentLapIsValid"] = "CurrentLapIsValid",
            ["SessionData.PreviousLapWasValid"] = "PreviousLapWasValid",
            ["carClass.carClassEnumString"] = "CarClass",
            // Added by PitChief.
            ["FuelData.FuelLeft"] = "FuelLeft",
            ["FuelData.FuelCapacity"] = "FuelCapacity",
            ["PitData.InPitlane"] = "InPitlane",
            ["SessionData.ClassPosition"] = "Position",
            ["SessionData.TimeDeltaFront"] = "GapAhead",
            ["SessionData.TimeDeltaBehind"] = "GapBehind",
            ["SessionData.SessionType"] = "SessionType",
            ["SessionData.SessionPhase"] = "SessionPhase",
            ["SessionData.SessionTimeRemaining"] = "SessionTimeRemaining",
            ["SessionData.SessionNumberOfLaps"] = "SessionNumberOfLaps",
            ["SessionData.CompletedLaps"] = "CompletedLaps",
            ["SessionData.PlayerLapTimeSessionBest"] = "LapTimeBest",
            ["SessionData.Flag"] = "Flag",
        };

        var actual = TelemetryChannels.All.ToDictionary(c => c.CrewChiefField, c => c.TelemetryField);

        Assert.Equal(expected.OrderBy(p => p.Key), actual.OrderBy(p => p.Key));
    }

    [Fact]
    public void Channels_do_not_include_opponent_data_in_v1()
    {
        Assert.DoesNotContain(TelemetryChannels.All, c =>
            c.CrewChiefField.Contains("Opponent", StringComparison.OrdinalIgnoreCase)
            || c.TelemetryField.Contains("Opponent", StringComparison.OrdinalIgnoreCase));
    }
}
