using System.Globalization;
using System.Text.Json;
using PitChief.Core.Race;

namespace PitChief.SimHub;

public enum SimHubParseKind
{
    /// <summary>A game session is on.</summary>
    Live,

    /// <summary>A valid response without game data (game menu, no game).</summary>
    NoGame,

    /// <summary>Not the shape PitChief knows (bad JSON, missing key fields).</summary>
    Unrecognized,
}

public sealed record SimHubParseResult(SimHubParseKind Kind, SimSnapshot? Snapshot)
{
    public static SimHubParseResult NoGame { get; } = new(SimHubParseKind.NoGame, null);

    public static SimHubParseResult Unrecognized { get; } = new(SimHubParseKind.Unrecognized, null);
}

/// <summary>
/// Reads SimHub's undocumented web API (spec §2.2 D1): <c>/api/GetGamedata</c> for the session and the player and
/// <c>/api/GetLeaderboarddata</c> for the field (field map: <c>docs/superpowers/spikes/2026-11-02-simhub-api.md</c>).
/// Never throws: a missing or mistyped field becomes null.
/// </summary>
public static class SimHubParser
{
    private static readonly string[] Corners = ["FrontLeft", "FrontRight", "RearLeft", "RearRight"];

    /// <summary>
    /// The fields this parser reads: <c>Root</c> and <c>NewData</c> of GetGamedata, <c>Leaderboard</c> root and
    /// <c>Opponent</c> entries of GetLeaderboarddata (objects inside an opponent field are read whole). Used by
    /// <c>tools/SimHubCapture prune</c> to cut recordings down to test fixtures; a test checks the list is complete.
    /// </summary>
    public static (IReadOnlySet<string> Root, IReadOnlySet<string> NewData, IReadOnlySet<string> Leaderboard, IReadOnlySet<string> Opponent) UsedFields { get; } =
    (
        new HashSet<string> { "NewData", "GameName", "GameRunning", "SessionId" },
        new HashSet<string>(
        [
            "BestLapTime", "Brake", "CarClass", "CarCoordinates", "CarModel", "Clutch", "CompletedLaps", "CurrentLap",
            "CurrentLapTime", "Fuel", "IsInPitLane", "IsLapValid", "IsSessionRestart", "LastLapTime", "MaxFuel", "PacketTime",
            "PlayerName", "Position", "Rpms", "Sector1Time", "Sector2Time", "SectorsCount", "SessionTimeLeft",
            "SessionTypeName", "SpeedKmh", "Throttle", "TotalLaps", "TrackId", "TrackIdWithConfig", "TrackLength",
            "TrackName", "TrackPositionMeters", "TrackPositionPercent", "Gear", "CurrentSectorIndex",
            "Sector1LastLapTime", "Sector2LastLapTime", "Sector3LastLapTime", "Sector1BestLapTime", "Sector2BestLapTime", "Sector3BestLapTime",
            "Flag_Checkered", "Flag_Black", "Flag_Blue", "Flag_Yellow", "Flag_White", "Flag_Orange", "Flag_Green",
            .. Corners.SelectMany(c => new[] { "TyreTemperature" + c, "TyrePressure" + c, "TyreWear" + c }),
        ]),
        new HashSet<string> { "SectorsCount", "Opponents" },
        new HashSet<string>
        {
            "BestLapTime", "BestSectorSplits", "CarClass", "CarModelExtraInfo", "CarName", "CarNumber", "Coordinates",
            "CurrentLap", "CurrentLapSectorTimes", "DidNotFinish", "FrontTyreCompound", "GaptoLeader", "GaptoPlayer", "Id",
            "IsCarInPit", "IsCarInPitLane", "IsConnected", "IsPlayer", "LapsToLeader", "LastLapSectorTimes", "LastLapTime",
            "Name", "PitCount", "Position", "PositionInClass", "Speed", "StartPosition", "TrackPositionPercent",
        }
    );

    public static SimHubParseResult Parse(string gameData, string? leaderboard, DateTimeOffset receivedAt)
    {
        JsonDocument? game = null;
        JsonDocument? field = null;
        try
        {
            game = TryParse(gameData);
            if (game is null || game.RootElement.ValueKind != JsonValueKind.Object) return SimHubParseResult.Unrecognized;
            var root = game.RootElement;
            if (!root.TryGetProperty("NewData", out var data)) return SimHubParseResult.Unrecognized;
            if (data.ValueKind == JsonValueKind.Null) return root.TryGetProperty("GameRunning", out _) ? SimHubParseResult.NoGame : SimHubParseResult.Unrecognized;
            if (data.ValueKind != JsonValueKind.Object || Str(data, "TrackId") is null || Time(data, "PacketTime") is not { } packet)
                return SimHubParseResult.Unrecognized;

            field = leaderboard is null ? null : TryParse(leaderboard);
            var opponents = field is { RootElement.ValueKind: JsonValueKind.Object } f && f.RootElement.TryGetProperty("Opponents", out var o)
                && o.ValueKind == JsonValueKind.Array ? o : (JsonElement?)null;

            var session = Session(root, data, field?.RootElement);
            var drivers = Drivers(opponents, session.TrackLength, Str(data, "PlayerName"));
            var player = Player(data, session.TrackLength, drivers);
            return new SimHubParseResult(SimHubParseKind.Live, new SimSnapshot(receivedAt, packet, session, player, drivers, FieldKnown: opponents is not null));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return SimHubParseResult.Unrecognized;
        }
        finally
        {
            game?.Dispose();
            field?.Dispose();
        }
    }

    private static SessionInfo Session(JsonElement root, JsonElement data, JsonElement? field)
    {
        var typeName = Str(data, "SessionTypeName") ?? "";
        return new SessionInfo
        {
            Game = Str(root, "GameName") ?? "",
            TrackId = Str(data, "TrackIdWithConfig") ?? Str(data, "TrackId")!,
            TrackName = Str(data, "TrackName") ?? "",
            TrackLength = Positive(Num(data, "TrackLength")),
            Kind = KindOf(typeName),
            SessionTypeName = typeName,
            TimeLeft = Positive(Seconds(data, "SessionTimeLeft")),
            TotalLaps = Int(data, "TotalLaps") is > 0 and var laps ? laps : null,
            Flag = FlagOf(data),
            SectorCount = (field is { ValueKind: JsonValueKind.Object } f ? Int(f, "SectorsCount") : null) ?? Int(data, "SectorsCount"),
            Restarted = Bool(data, "IsSessionRestart") == true,
            SourceSessionId = Str(root, "SessionId"),
        };
    }

    private static PlayerTelemetry Player(JsonElement data, double? trackLength, IReadOnlyList<DriverState> drivers)
    {
        var me = drivers.FirstOrDefault(d => d.IsPlayer);
        var position = Int(data, "Position") ?? me?.Position;
        var coordinates = Coordinates(data, "CarCoordinates");
        return new PlayerTelemetry
        {
            Name = Str(data, "PlayerName"),
            CarModel = Str(data, "CarModel"),
            CarClass = Str(data, "CarClass"),
            Throttle = Pedal(data, "Throttle"),
            Brake = Pedal(data, "Brake"),
            Clutch = Pedal(data, "Clutch"),
            Gear = GearOf(data),
            Rpm = Num(data, "Rpms"),
            SpeedMs = Num(data, "SpeedKmh") / 3.6,
            LapDistance = PlayerDistance(data, trackLength) ?? me?.LapDistance,
            X = coordinates?.X,
            Z = coordinates?.Z,
            CurrentLap = Int(data, "CurrentLap"),
            CurrentSectorIndex = Int(data, "CurrentSectorIndex"),
            CompletedLaps = Int(data, "CompletedLaps"),
            Position = position,
            CurrentLapTime = Seconds(data, "CurrentLapTime") is >= 0 and var t ? t : null,
            LastLapTime = Positive(Seconds(data, "LastLapTime")),
            BestLapTime = Positive(Seconds(data, "BestLapTime")),
            LapValid = Bool(data, "IsLapValid"),
            Fuel = Num(data, "Fuel"),
            FuelCapacity = Positive(Num(data, "MaxFuel")),
            InPitLane = Bool(data, "IsInPitLane"),
            GapAhead = GapAt(drivers, position - 1),
            GapBehind = GapAt(drivers, position + 1),
            CurrentSectors = new SectorTimes(Positive(Seconds(data, "Sector1Time")), Positive(Seconds(data, "Sector2Time")), null),
            LastSectors = PlayerSectors(data, "LastLapTime"),
            BestSectors = PlayerSectors(data, "BestLapTime"),
            Tyres = new TyreReadings(
                [.. Corners.Select(c => Num(data, "TyreTemperature" + c))],
                [.. Corners.Select(c => Num(data, "TyrePressure" + c))],
                [.. Corners.Select(c => Num(data, "TyreWear" + c))]),
        };
    }

    // The gap to the car at a standings position, from that car's gap to the player.
    private static double? GapAt(IReadOnlyList<DriverState> drivers, int? position)
        => position is { } p && drivers.FirstOrDefault(d => d.Position == p)?.GapToPlayer is { } gap ? Math.Abs(gap) : null;

    private static SectorTimes PlayerSectors(JsonElement data, string suffix)
        => new(Positive(Seconds(data, "Sector1" + suffix)), Positive(Seconds(data, "Sector2" + suffix)), Positive(Seconds(data, "Sector3" + suffix)));

    // LMU often reports -1 here; the field's entry for the player then has the position.
    private static double? PlayerDistance(JsonElement data, double? trackLength)
    {
        if (Num(data, "TrackPositionPercent") is not { } pct || pct < 0) return null;
        return Num(data, "TrackPositionMeters") is { } metres && metres >= 0 ? metres : pct * trackLength;
    }

    private static IReadOnlyList<DriverState> Drivers(JsonElement? opponents, double? trackLength, string? playerName)
    {
        if (opponents is not { } list) return [];

        var entries = list.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object && Str(o, "Name") is not null).ToList();
        var baseKeys = entries.Select(o => Str(o, "Id") ?? $"{Str(o, "Name")}#{Str(o, "CarNumber")}").ToList();

        var drivers = new List<DriverState>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var n = 0; n < entries.Count; n++)
        {
            var o = entries[n];
            var name = Str(o, "Name")!;
            var key = UniqueKey(StableKey(baseKeys[n], n, entries, baseKeys), keys);
            var coordinates = Coordinates(o, "Coordinates");
            drivers.Add(new DriverState
            {
                Key = key,
                Name = name,
                Number = Str(o, "CarNumber"),
                Car = Str(o, "CarModelExtraInfo") ?? Str(o, "CarName"),
                CarClass = Str(o, "CarClass"),
                IsPlayer = Bool(o, "IsPlayer") == true,
                Position = Positive(Int(o, "Position")),
                ClassPosition = Positive(Int(o, "PositionInClass")),
                StartPosition = Positive(Int(o, "StartPosition")),
                Lap = Int(o, "CurrentLap"),
                LapDistance = Num(o, "TrackPositionPercent") is >= 0 and var pct ? pct * trackLength : null,
                X = coordinates?.X,
                Z = coordinates?.Z,
                SpeedMs = Num(o, "Speed") / 3.6,
                CurrentSectors = Cumulative(o, "CurrentLapSectorTimes"),
                LastSectors = Cumulative(o, "LastLapSectorTimes"),
                BestSectors = Splits(o, "BestSectorSplits"),
                LastLap = Positive(Seconds(o, "LastLapTime")),
                BestLap = Positive(Seconds(o, "BestLapTime")),
                GapToLeader = Num(o, "GaptoLeader"),
                GapToPlayer = Num(o, "GaptoPlayer"),
                LapsDown = Int(o, "LapsToLeader"),
                InPit = Bool(o, "IsCarInPit") == true,
                InPitLane = Bool(o, "IsCarInPitLane") == true,
                PitStops = Int(o, "PitCount"),
                Tyre = Str(o, "FrontTyreCompound"),
                Connected = Bool(o, "IsConnected") != false,
                Retired = Bool(o, "DidNotFinish") == true,
            });
        }

        // Without a player flag (seen in SimHub's model, kept as a fallback) the player is the entry with their name.
        if (!drivers.Any(d => d.IsPlayer) && playerName is not null && drivers.FindIndex(d => d.Name == playerName) is >= 0 and var i)
            drivers[i] = drivers[i] with { IsPlayer = true };

        return drivers;
    }

    // Two cars with the same key (same driver name online): tell them apart by car number, then by car, so the key
    // stays with the car when they swap places; only identical cars fall back to list order (UniqueKey).
    private static string StableKey(string key, int index, List<JsonElement> entries, List<string> keys)
    {
        var same = Enumerable.Range(0, entries.Count).Where(j => keys[j] == key).ToList();
        if (same.Count < 2) return key;

        foreach (var field in new[] { "CarNumber", "CarName" })
        {
            var values = same.Select(j => Str(entries[j], field)).ToList();
            if (values.All(v => v is not null) && values.Distinct().Count() == values.Count) return $"{key}#{Str(entries[index], field)}";
        }

        return key;
    }

    private static string UniqueKey(string key, HashSet<string> taken)
    {
        var candidate = key;
        for (var n = 2; !taken.Add(candidate); n++) candidate = $"{key}~{n}";
        return candidate;
    }

    // { "Data": { "1": { "SectorTimeMS": 36237 }, "2": { "SectorTimeMS": 85134 }, ... } }: splits since the lap start.
    private static SectorTimes Cumulative(JsonElement o, string name)
    {
        var at = SectorValues(o, name, "SectorTimeMS");
        return new SectorTimes(at[0], at[1] - at[0], at[2] - at[1]);
    }

    private static SectorTimes Splits(JsonElement o, string name)
    {
        var at = SectorValues(o, name, "SplitTimeMS");
        return new SectorTimes(at[0], at[1], at[2]);
    }

    private static double?[] SectorValues(JsonElement o, string name, string valueName)
    {
        var values = new double?[3];
        if (o.TryGetProperty(name, out var times) && times.ValueKind == JsonValueKind.Object
            && times.TryGetProperty("Data", out var sectors) && sectors.ValueKind == JsonValueKind.Object)
        {
            for (var i = 0; i < 3; i++)
            {
                if (sectors.TryGetProperty((i + 1).ToString(CultureInfo.InvariantCulture), out var s) && s.ValueKind == JsonValueKind.Object)
                    values[i] = Positive(Num(s, valueName)) / 1000;
            }
        }

        return values;
    }

    private static (double X, double Z)? Coordinates(JsonElement e, string name)
        => e.TryGetProperty(name, out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() >= 3
           && c[0].ValueKind == JsonValueKind.Number && c[2].ValueKind == JsonValueKind.Number
            ? (c[0].GetDouble(), c[2].GetDouble())
            : null;

    private static SessionKind KindOf(string name)
    {
        var n = name.ToUpperInvariant();
        if (n.Length == 0) return SessionKind.Unknown;
        if (n.Contains("PRACT", StringComparison.Ordinal) || n.Contains("TRAIN", StringComparison.Ordinal)) return SessionKind.Practice;
        if (n.Contains("QUAL", StringComparison.Ordinal)) return SessionKind.Qualifying;
        return n.Contains("RACE", StringComparison.Ordinal) ? SessionKind.Race : SessionKind.Other;
    }

    private static RaceFlag FlagOf(JsonElement data)
    {
        (string Field, RaceFlag Flag)[] order =
        [
            ("Flag_Checkered", RaceFlag.Chequered), ("Flag_Black", RaceFlag.Black), ("Flag_Blue", RaceFlag.Blue),
            ("Flag_Yellow", RaceFlag.Yellow), ("Flag_White", RaceFlag.White), ("Flag_Orange", RaceFlag.Orange), ("Flag_Green", RaceFlag.Green),
        ];
        foreach (var (field, flag) in order)
            if (Int(data, field) is > 0) return flag;
        return RaceFlag.None;
    }

    private static int? GearOf(JsonElement data)
    {
        if (!data.TryGetProperty("Gear", out var g)) return null;
        if (g.ValueKind == JsonValueKind.Number) return g.TryGetInt32(out var n) ? n : null;
        if (g.ValueKind != JsonValueKind.String) return null;
        return g.GetString() switch
        {
            "N" => 0,
            "R" => -1,
            var s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
            _ => null,
        };
    }

    private static double? Pedal(JsonElement e, string name) => Num(e, name) is { } v ? Math.Clamp(v / 100, 0, 1) : null;

    private static JsonDocument? TryParse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static double? Num(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;

    private static int? Int(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    // SimHub sends some flags as 0/1 numbers (IsInPitLane) and others as booleans.
    private static bool? Bool(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.TryGetInt32(out var i) ? i != 0 : null,
            _ => null,
        };
    }

    // "hh:mm:ss.fffffff" (TimeSpan), possibly negative; a bare number is taken as seconds.
    private static double? Seconds(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetDouble(out var d) ? d : null;
        return v.ValueKind == JsonValueKind.String && TimeSpan.TryParse(v.GetString(), CultureInfo.InvariantCulture, out var t) ? t.TotalSeconds : null;
    }

    private static DateTimeOffset? Time(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
           && DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    private static double? Positive(double? v) => v is > 0 ? v : null;

    private static int? Positive(int? v) => v is > 0 ? v : null;
}
