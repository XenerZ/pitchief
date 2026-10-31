using System.Text.Encodings.Web;
using System.Text.Json;
using PitChief.Core;

namespace PitChief.Bridge.Config;

/// <summary>
/// Writes CrewChief's <c>mqtt_telemetry.json</c> so it publishes to PitChief's local broker, keeping what the user
/// had there so it can be put back.
/// </summary>
/// <remarks>
/// The first <see cref="Write"/> records the state before PitChief touched the file: a copy in
/// <c>mqtt_telemetry.original.json</c> if the file existed, otherwise an <c>mqtt_telemetry.original.absent</c>
/// marker (M0/E3: the file does not exist on a fresh CrewChief install). Later writes leave that record alone.
/// </remarks>
public sealed class MqttConfigWriter(CrewChiefPaths paths, string backupsFolder)
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private string OriginalBackupPath => Path.Combine(backupsFolder, "mqtt_telemetry.original.json");

    private string AbsentMarkerPath => Path.Combine(backupsFolder, "mqtt_telemetry.original.absent");

    public void Write(int brokerPort)
    {
        RecordOriginalOnce();

        var config = new MqttTelemetryConfig(
            Server: "127.0.0.1",
            Topic: "crewchief",
            Login: "",
            Password: "",
            Port: brokerPort,
            UpdateRateLimit: 0,
            SubscribeTopic: "/coach",
            UseTLS: false,
            AllowSoundDownload: false,
            DebugResponse: false,
            Channels: TelemetryChannels.All);

        AtomicFile.WriteAllText(paths.MqttConfigPath, JsonSerializer.Serialize(config, WriteOptions));
    }

    /// <summary>
    /// Puts back the file as it was before PitChief's first write (or deletes it if there was none). Does nothing if
    /// PitChief never wrote. The record is cleared, so the next <see cref="Write"/> captures the then-current file.
    /// </summary>
    public void RestoreOriginal()
    {
        if (File.Exists(OriginalBackupPath))
        {
            Directory.CreateDirectory(paths.DocumentsFolder);
            var temp = Path.Combine(paths.DocumentsFolder, $"mqtt_telemetry.json.{Guid.NewGuid():N}.tmp");
            try
            {
                // Byte-exact copy through a temp file in the same folder, so the file is never half-restored.
                File.Copy(OriginalBackupPath, temp);
                File.Move(temp, paths.MqttConfigPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }

            File.Delete(OriginalBackupPath);
        }
        else if (File.Exists(AbsentMarkerPath))
        {
            File.Delete(paths.MqttConfigPath);
            File.Delete(AbsentMarkerPath);
        }
    }

    private void RecordOriginalOnce()
    {
        if (File.Exists(OriginalBackupPath) || File.Exists(AbsentMarkerPath)) return;

        Directory.CreateDirectory(backupsFolder);
        if (File.Exists(paths.MqttConfigPath))
        {
            var temp = OriginalBackupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.Copy(paths.MqttConfigPath, temp);
            File.Move(temp, OriginalBackupPath);
        }
        else
        {
            AtomicFile.WriteAllText(AbsentMarkerPath, "mqtt_telemetry.json did not exist before PitChief wrote it.");
        }
    }

    private sealed record MqttTelemetryConfig(
        string Server,
        string Topic,
        string Login,
        string Password,
        int Port,
        int UpdateRateLimit,
        string SubscribeTopic,
        bool UseTLS,
        bool AllowSoundDownload,
        bool DebugResponse,
        IReadOnlyList<TelemetryChannel> Channels);
}
