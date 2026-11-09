using PitChief.Telemetry.Radio;
using PitChief.Tests.TestSupport;

namespace PitChief.Tests.Radio;

/// <summary>
/// Which side is right, checked on real laps (the in-game test heard "left" for a car on the right, in AC). Monza runs
/// clockwise (mostly right-handers) and COTA anticlockwise: summed over a lap, the heading must turn to the right at
/// Monza and to the left at COTA, measured with the spotter's own <see cref="Spotter.RightOf"/>.
/// </summary>
public sealed class SpotterSideTests
{
    /// <summary>Total turning of the player's path in laps (+1 = one full turn to the right), points 5 m apart.</summary>
    private static async Task<double> TurnsToTheRight(string fixture)
    {
        var snapshots = await SimHubRecording.SnapshotsAsync(fixture);
        var points = new List<(double X, double Z)>();
        foreach (var s in snapshots)
        {
            if (s.Player is not { X: { } x, Z: { } z }) continue;
            if (points.Count == 0 || Math.Sqrt(Math.Pow(x - points[^1].X, 2) + Math.Pow(z - points[^1].Z, 2)) >= 5) points.Add((x, z));
        }

        var total = 0.0;
        for (var i = 2; i < points.Count; i++)
        {
            var (h1x, h1z) = (points[i - 1].X - points[i - 2].X, points[i - 1].Z - points[i - 2].Z);
            var (h2x, h2z) = (points[i].X - points[i - 1].X, points[i].Z - points[i - 1].Z);
            var angle = Math.Atan2(Spotter.RightOf(h1x, h1z, h2x, h2z), h1x * h2x + h1z * h2z);
            if (Math.Abs(angle) < 1) total += angle; // a jump (pit teleport, restart) is not turning
        }

        return total / (2 * Math.PI);
    }

    [Fact]
    public async Task Monza_in_ac_turns_to_the_right()
    {
        // ac-laps holds about three laps of Monza 66 junior.
        Assert.InRange(await TurnsToTheRight(SimHubRecording.Ac), 2.5, 4);
    }

    [Fact]
    public async Task Cota_in_lmu_turns_to_the_left()
    {
        // lmu-laps holds about one lap of COTA.
        Assert.InRange(await TurnsToTheRight(SimHubRecording.Lmu), -1.5, -0.5);
    }
}
