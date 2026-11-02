using PitChief.Bridge;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.SimHub;
using PitChief.Telemetry.Laps;

namespace PitChief.Tests.TestSupport;

/// <summary>
/// Replays a step 0 SimHub recording (<c>Fixtures/SimHub/*.pcrec</c>, pruned) through a <see cref="LapRecorder"/>:
/// <c>ac-laps.pcrec</c> is AC Monza 66 junior (laps 1-4, run 1), <c>lmu-laps.pcrec</c> is LMU COTA (lap 2 complete).
/// </summary>
internal static class SimHubRecording
{
    public const string Ac = "ac-laps.pcrec";
    public const string Lmu = "lmu-laps.pcrec";

    public static string PathOf(string fixture) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "SimHub", fixture);

    /// <param name="keepEvery">Keep every n-th SimHub update only (thins 10 Hz to 5 Hz with 2).</param>
    public static async Task<(IReadOnlyList<RecordedLap> Laps, long Events)> ReplayAsync(string fixture, int keepEvery = 1)
    {
        var laps = new List<RecordedLap>();
        var input = new RecorderInput(laps, keepEvery);
        var events = await new SessionReplayer().ReplayAsync(PathOf(fixture), input, 0, CancellationToken.None);
        return (laps, events);
    }

    private sealed class RecorderInput(List<RecordedLap> laps, int keepEvery) : IBridgeInput
    {
        private int _seen;
        private readonly SessionTracker _sessions = new(new SystemClock());
        private double? _trackLength;
        private LapRecorder? _recorder;

        public void OnMqtt(MqttInbound inbound)
        {
        }

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot)
        {
        }

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt)
        {
            if (_seen++ % keepEvery != 0) return;
            if (SimHubParser.Parse(gameData, leaderboard, receivedAt).Snapshot is not { Player: { } player } snapshot) return;
            _trackLength = snapshot.Session.TrackLength;
            _recorder ??= new LapRecorder(() => _trackLength);
            if (_recorder.OnSample(_sessions.Track(snapshot), player) is { } lap) laps.Add(lap);
        }
    }
}
