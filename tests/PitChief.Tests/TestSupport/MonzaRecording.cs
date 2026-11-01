using PitChief.Bridge;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Telemetry;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.TestSupport;

/// <summary>Replays the real Monza fixture recording through a <see cref="LapRecorder"/>.</summary>
internal static class MonzaRecording
{
    public static async Task<(IReadOnlyList<RecordedLap> Laps, long Events)> ReplayAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Recordings", "monza-3laps.pcrec");
        var laps = new List<RecordedLap>();
        var input = new RecorderInput(new LapRecorder(() => null), laps);
        var events = await new SessionReplayer().ReplayAsync(path, input, 0, CancellationToken.None);
        return (laps, events);
    }

    private sealed class RecorderInput(LapRecorder recorder, List<RecordedLap> laps) : IBridgeInput
    {
        public void OnMqtt(MqttInbound inbound)
        {
            if (!TelemetryMessageParser.TryParse(inbound, out var message)) return;
            var lap = recorder.OnFrame(message.Session, TelemetryFrame.From(message));
            if (lap is not null) laps.Add(lap);
        }

        public void OnSharedMemory(PitChief.Bridge.SharedMemory.CrewChiefSharedSnapshot? snapshot)
        {
        }
    }
}
