using PitChief.Bridge.State;
using PitChief.Core.Race;
using PitChief.Core.Radio;

namespace PitChief.Tests.Radio;

/// <summary>Synthetic race states for the spotter and the engineer: the player drives along +Z (right = −X in SimHub's X/Z, see Spotter.RightOf).</summary>
internal static class RadioScenes
{
    public static readonly DateTimeOffset Start = new(2026, 11, 4, 12, 0, 0, TimeSpan.Zero);

    public static RaceState State(double t, double playerZ, double playerSpeed, IReadOnlyList<DriverState> rivals, bool pitLane = false, double playerX = 0)
    {
        var at = Start.AddSeconds(t);
        var info = new SessionInfo { Game = "AssettoCorsa", TrackId = "test", Kind = SessionKind.Race };
        var player = new PlayerTelemetry { X = playerX, Z = playerZ, SpeedMs = playerSpeed, InPitLane = pitLane };
        var drivers = rivals.Prepend(new DriverState { Key = "me", Name = "Me", IsPlayer = true, X = playerX, Z = playerZ }).ToList();
        return RaceState.Empty with
        {
            Info = info,
            Player = player,
            Drivers = drivers,
            Snapshot = new SimSnapshot(at, at, info, player, drivers),
        };
    }

    public static DriverState Rival(string key, double x, double z, double? speed = null, bool pitLane = false)
        => new() { Key = key, Name = key, X = x, Z = z, SpeedMs = speed, InPitLane = pitLane };

    /// <summary>
    /// Runs the spotter for <paramref name="seconds"/> with a sample every 33 ms; the player at <paramref name="speed"/> m/s,
    /// rivals from <paramref name="rivals"/> (time, player Z → rivals). Returns every call with its time.
    /// </summary>
    public static List<(double T, string Id)> Drive(
        PitChief.Telemetry.Radio.Spotter spotter, double seconds, Func<double, double, IReadOnlyList<DriverState>> rivals,
        double speed = 40, double from = 0, Func<double, bool>? pitLane = null, Func<double, double>? playerZ = null)
    {
        var calls = new List<(double, string)>();
        for (var t = from; t <= from + seconds + 1e-9; t += 0.033)
        {
            var z = playerZ?.Invoke(t) ?? speed * t;
            foreach (var call in spotter.Update(State(t, z, speed, rivals(t, z), pitLane?.Invoke(t) ?? false)))
                calls.AddRange(call.Parts.OfType<Phrase>().Select(p => (t, p.Id)));
        }

        return calls;
    }
}
