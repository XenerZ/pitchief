namespace PitChief.Tests.Bridge;

/// <summary>Minimal SimHub <c>/api/GetGamedata</c> bodies for bridge tests (shape from step 0).</summary>
internal static class SimHubJson
{
    private static long _packet;

    /// <summary>A live game-data response on <paramref name="lap"/> with a fresh PacketTime each call.</summary>
    public static string Game(int lap, double fuel = 30)
    {
        var packet = new DateTimeOffset(2026, 11, 2, 21, 0, 0, TimeSpan.Zero).AddMilliseconds(100 * Interlocked.Increment(ref _packet));
        return $$$"""
            {"GameName":"LMU","GameRunning":true,"SessionId":"s1","NewData":{"TrackId":"Le Mans","TrackLength":13626.0,
            "SessionTypeName":"Race","PlayerName":"Bartek","CarModel":"Porsche 963","CurrentLap":{{{lap}}},"Fuel":{{{fuel.ToString(System.Globalization.CultureInfo.InvariantCulture)}}},
            "PacketTime":"{{{packet:O}}}"}}
            """;
    }
}
