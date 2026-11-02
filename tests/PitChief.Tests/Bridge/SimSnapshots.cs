using PitChief.Core.Race;

namespace PitChief.Tests.Bridge;

/// <summary>Hand-made SimHub snapshots for bridge tests.</summary>
internal static class SimSnapshots
{
    public static readonly DateTimeOffset At = new(2026, 11, 2, 21, 0, 0, TimeSpan.Zero);

    public static SimSnapshot Snap(
        int lap = 1,
        double? fuel = 30,
        double lapTime = 10,
        string game = "AssettoCorsa",
        string track = "ks_monza66-junior",
        double trackLength = 2395.6,
        string car = "Mazda MX5 Cup",
        string sessionType = "RACE",
        bool restarted = false,
        string? sessionId = "s1",
        bool inPit = false,
        IReadOnlyList<DriverState>? drivers = null) =>
        new(At, At,
            new SessionInfo
            {
                Game = game,
                TrackId = track,
                TrackLength = trackLength,
                SessionTypeName = sessionType,
                Kind = SessionKind.Race,
                Restarted = restarted,
                SourceSessionId = sessionId,
            },
            new PlayerTelemetry
            {
                Name = "Bartek",
                CarModel = car,
                CurrentLap = lap,
                CompletedLaps = lap - 1,
                CurrentLapTime = lapTime,
                Fuel = fuel,
                InPitLane = inPit,
            },
            drivers ?? []);

    public static DriverState Driver(string name, int position) => new() { Key = name, Name = name, Position = position };
}
