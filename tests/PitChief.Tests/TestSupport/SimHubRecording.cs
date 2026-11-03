using System.IO.Compression;
using System.Text.Json;
using PitChief.Bridge;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Core.Race;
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

    /// <summary>AC Monza 66 junior run 2, 60-220 s: 5 AI rivals complete lap 2 (the player learns the sectors on lap 1).</summary>
    public const string AcField = "ac-field.pcrec";

    /// <summary>LMU COTA, 400-650 s of game data: 17 rivals, several complete laps while the player does lap 2.</summary>
    public const string LmuField = "lmu-field.pcrec";

    public static string PathOf(string fixture) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "SimHub", fixture);

    /// <summary>
    /// Every parsed live snapshot of a recording, its <see cref="SimSnapshot.ReceivedAt"/> taken from the recording's own
    /// clock (a fixed epoch + <see cref="RecordedEvent.TimeMs"/>), each game-data event paired with the field recorded after it.
    /// </summary>
    public static async Task<IReadOnlyList<SimSnapshot>> SnapshotsAsync(string fixture)
    {
        var epoch = new DateTimeOffset(2026, 11, 2, 21, 0, 0, TimeSpan.Zero);
        var list = new List<SimSnapshot>();
        RecordedEvent? pending = null;
        void Flush(string? field)
        {
            if (pending is not null && SimHubParser.Parse(pending.Payload, field, epoch.AddMilliseconds(pending.TimeMs)).Snapshot is { } s)
                list.Add(s);
            pending = null;
        }

        using var reader = new StreamReader(new GZipStream(File.OpenRead(PathOf(fixture)), CompressionMode.Decompress));
        while (await reader.ReadLineAsync() is { } line)
        {
            if (JsonSerializer.Deserialize<RecordedEvent>(line) is not { } e) continue;
            if (e.Kind == RecordedEvent.SimHubKind)
            {
                Flush(null);
                pending = e;
            }
            else if (e.Kind == RecordedEvent.SimHubLeaderboardKind)
            {
                Flush(e.Payload);
            }
        }
        Flush(null);
        return list;
    }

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
