using PitChief.Bridge.State;
using PitChief.Core.Race;
using PitChief.Core.Radio;
using PitChief.Telemetry.Radio;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Radio;

/// <summary>The spotter on recorded sessions: it calls a side only with a rival really close, and does not chatter.</summary>
public sealed class SpotterRecordingTests
{
    /// <summary>
    /// The alongside box reaches sqrt(4.5² + 6²) = 7.5 m; the recorded rival position can be ~0.1 s older than the
    /// player's (SimHub's leaderboard), up to ~2.5 m at racing speed.
    /// </summary>
    private const double MaxRawDistance = 10;

    [Theory]
    [InlineData(SimHubRecording.LmuField)]
    [InlineData(SimHubRecording.AcField)]
    public async Task Calls_only_with_a_car_close(string fixture)
    {
        var snapshots = await SimHubRecording.SnapshotsAsync(fixture);
        var spotter = new Spotter();
        IReadOnlyList<DriverState> field = [];
        var sideCalls = 0;

        foreach (var snapshot in snapshots)
        {
            if (snapshot.FieldKnown) field = snapshot.Drivers;
            var state = RaceState.Empty with { Info = snapshot.Session, Player = snapshot.Player, Drivers = field, Snapshot = snapshot };
            foreach (var call in spotter.Update(state))
            {
                var id = ((Phrase)call.Parts[0]).Id;
                if (id is not (PhraseIds.SpotLeft or PhraseIds.SpotRight or PhraseIds.SpotThreeWide)) continue;
                sideCalls++;
                var nearest = field.Where(d => !d.IsPlayer && d.X is not null && d.Z is not null)
                    .Min(d => Math.Sqrt(Math.Pow(d.X!.Value - snapshot.Player!.X!.Value, 2) + Math.Pow(d.Z!.Value - snapshot.Player.Z!.Value, 2)));
                Assert.True(nearest <= MaxRawDistance, $"{id} at {snapshot.ReceivedAt:HH:mm:ss.fff} with the nearest car {nearest:0.0} m away");
            }
        }

        Assert.True(snapshots.Count > 100);
        Assert.InRange(sideCalls, 0, 20);
    }
}
