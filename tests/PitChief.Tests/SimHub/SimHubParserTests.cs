using System.Text.Json.Nodes;
using PitChief.Core.Race;
using PitChief.SimHub;

namespace PitChief.Tests.SimHub;

/// <summary>SimHub's GetGamedata + GetLeaderboarddata responses recorded in AC and LMU (step 0) into the race model.</summary>
public sealed class SimHubParserTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 2, 21, 0, 0, TimeSpan.Zero);

    internal static string Fixture(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "SimHub", name));

    private static SimHubParseResult Parse(string state, string game)
    {
        var lb = Path.Combine(AppContext.BaseDirectory, "Fixtures", "SimHub", $"{game}-{state}.leaderboard.json");
        return SimHubParser.Parse(Fixture($"{game}-{state}.gamedata.json"), File.Exists(lb) ? File.ReadAllText(lb) : null, At);
    }

    [Fact]
    public void Ac_track_snapshot_has_session_player_and_field()
    {
        var r = Parse("track", "ac");

        Assert.Equal(SimHubParseKind.Live, r.Kind);
        var s = r.Snapshot!;
        Assert.Equal("AssettoCorsa", s.Session.Game);
        Assert.Equal("ks_monza66-junior", s.Session.TrackId);
        Assert.Equal(2395.594, s.Session.TrackLength!.Value, 3);
        Assert.Equal(SessionKind.Race, s.Session.Kind);
        Assert.Equal(7, s.Session.TotalLaps);
        Assert.Null(s.Session.TimeLeft);           // negative in a lap race
        Assert.Equal(3, s.Session.SectorCount);

        var p = s.Player!;
        Assert.Equal("Bartłomiej Dąbrowski", p.Name);
        Assert.Equal(1.0, p.Throttle);              // SimHub sends 0-100
        Assert.Equal(5, p.Gear);                    // SimHub sends text
        Assert.Equal(182.28 / 3.6, p.SpeedMs!.Value, 3);
        Assert.Equal(62.285, p.LastLapTime!.Value, 3);
        Assert.Equal(2, p.CompletedLaps);
        Assert.Equal(6, p.Position);
        Assert.False(p.InPitLane);
        Assert.Equal(6.540, p.GapAhead!.Value, 3);
        Assert.Null(p.GapBehind);                   // last place
        Assert.NotNull(p.LapDistance);

        Assert.Equal(6, s.Drivers.Count);
        Assert.Single(s.Drivers, d => d.IsPlayer);
        Assert.All(s.Drivers, d => Assert.NotNull(d.X));
        Assert.Equal(s.Drivers.Count, s.Drivers.Select(d => d.Key).Distinct().Count());
        Assert.All(s.Drivers, d => Assert.Equal(SectorTimes.Empty, d.BestSectors));   // AC gives no opponent sectors
    }

    [Fact]
    public void Lmu_track_snapshot_has_opponent_coordinates_and_sectors()
    {
        var s = Parse("track", "lmu").Snapshot!;

        Assert.Equal("LMU", s.Session.Game);
        Assert.Equal(SessionKind.Practice, s.Session.Kind);
        Assert.Equal(18, s.Drivers.Count);
        Assert.All(s.Drivers, d => Assert.NotNull(d.X));

        var farfus = s.Drivers.Single(d => d.Name == "Augusto Farfus");
        Assert.Equal(new SectorTimes(36.237, 48.897, 44.507), Round(farfus.BestSectors));
        Assert.Equal(new SectorTimes(36.237, 48.897, 44.507), Round(farfus.LastSectors));   // cumulative splits in the JSON

        Assert.Equal(11.076, s.Player!.GapAhead!.Value, 3);
        Assert.Equal(12.404, s.Player.GapBehind!.Value, 3);
    }

    [Fact]
    public void Player_current_sector_index_is_read() => Assert.Equal(1, Parse("track", "ac").Snapshot!.Player!.CurrentSectorIndex);

    [Fact]
    public void Lmu_player_distance_comes_from_the_field_when_gamedata_has_none()
    {
        var s = Parse("track", "lmu").Snapshot!;   // NewData.TrackPositionPercent is -1 here
        Assert.Equal(0.9999041620835003 * 5497.359375, s.Player!.LapDistance!.Value, 2);
    }

    [Theory]
    [InlineData("ac")]
    [InlineData("lmu")]
    public void Pit_snapshot_marks_player_in_pit_lane(string game) => Assert.True(Parse("pits", game).Snapshot!.Player!.InPitLane);

    [Theory]
    [InlineData("ac")]
    [InlineData("lmu")]
    public void Menu_snapshot_is_no_game(string game) => Assert.Equal(SimHubParseKind.NoGame, Parse("menu", game).Kind);

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("[1,2]")]
    [InlineData("{\"NewData\":{\"Throttle\":1}}")]
    public void Garbage_is_unrecognized(string json) => Assert.Equal(SimHubParseKind.Unrecognized, SimHubParser.Parse(json, null, At).Kind);

    [Fact]
    public void Garbage_leaderboard_leaves_the_field_empty()
    {
        var r = SimHubParser.Parse(Fixture("ac-track.gamedata.json"), "not json", At);
        Assert.Equal(SimHubParseKind.Live, r.Kind);
        Assert.Empty(r.Snapshot!.Drivers);
    }

    [Fact]
    public void Wrong_field_types_become_null()
    {
        var game = JsonNode.Parse(Fixture("ac-track.gamedata.json"))!;
        game["NewData"]!["Throttle"] = "x";
        game["NewData"]!["Position"] = new JsonObject();
        game["NewData"]!["Gear"] = new JsonArray();

        var p = SimHubParser.Parse(game.ToJsonString(), null, At).Snapshot!.Player!;

        Assert.Null(p.Throttle);
        Assert.Null(p.Position);
        Assert.Null(p.Gear);
    }

    [Fact]
    public void Duplicate_names_get_unique_keys()
    {
        var field = JsonNode.Parse(Fixture("ac-track.leaderboard.json"))!;
        var opponents = field["Opponents"]!.AsArray();
        foreach (var o in opponents.Take(2))
        {
            o!["Id"] = "";
            o["Name"] = "N";
            o["CarNumber"] = "7";
        }

        var keys = SimHubParser.Parse(Fixture("ac-track.gamedata.json"), field.ToJsonString(), At).Snapshot!.Drivers.Select(d => d.Key).ToList();

        Assert.Contains("N#7", keys);
        Assert.Contains("N#7~2", keys);
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Opponents\":null}")]
    public void Leaderboard_without_a_field_keeps_the_player_and_marks_the_field_unknown(string field)
    {
        // Review I4: a non-object leaderboard root made the whole packet unrecognised.
        var r = SimHubParser.Parse(Fixture("ac-track.gamedata.json"), field, At);

        Assert.Equal(SimHubParseKind.Live, r.Kind);
        Assert.NotNull(r.Snapshot!.Player);
        Assert.False(r.Snapshot.FieldKnown);
    }

    [Fact]
    public void Same_name_drivers_keep_their_keys_when_they_swap_places()
    {
        // Review I2: "~2" followed the standings order, so two "Player" cars swapped histories when they swapped places.
        string Field(int posOf7, int posOf12)
        {
            var field = JsonNode.Parse(Fixture("ac-track.leaderboard.json"))!;
            var o = field["Opponents"]!.AsArray();
            var seven = o[0]!.AsObject();
            var twelve = o[1]!.AsObject();
            (seven["Id"], seven["Name"], seven["CarNumber"], seven["Position"]) = ("Player", "Player", "7", posOf7);
            (twelve["Id"], twelve["Name"], twelve["CarNumber"], twelve["Position"]) = ("Player", "Player", "12", posOf12);
            if (posOf7 > posOf12) (o[0], o[1]) = (twelve.DeepClone(), seven.DeepClone());
            return field.ToJsonString();
        }

        string KeyOf7(string field) => SimHubParser.Parse(Fixture("ac-track.gamedata.json"), field, At).Snapshot!.Drivers.Single(d => d.Number == "7").Key;

        Assert.Equal(KeyOf7(Field(1, 2)), KeyOf7(Field(2, 1)));
    }

    [Fact]
    public void Player_found_by_name_when_flag_missing()
    {
        var field = JsonNode.Parse(Fixture("ac-track.leaderboard.json"))!;
        foreach (var o in field["Opponents"]!.AsArray()) o!.AsObject().Remove("IsPlayer");

        var drivers = SimHubParser.Parse(Fixture("ac-track.gamedata.json"), field.ToJsonString(), At).Snapshot!.Drivers;

        Assert.Equal("Bartłomiej Dąbrowski", Assert.Single(drivers, d => d.IsPlayer).Name);
    }

    [Theory]
    [InlineData("ac", "track")]
    [InlineData("lmu", "track")]
    [InlineData("lmu", "pits")]
    public void Pruned_fixtures_parse_the_same(string game, string state)
    {
        var data = Fixture($"{game}-{state}.gamedata.json");
        var field = Fixture($"{game}-{state}.leaderboard.json");

        var full = SimHubParser.Parse(data, field, At).Snapshot!;
        var pruned = SimHubParser.Parse(SimHubPrune.GameData(data), SimHubPrune.Leaderboard(field), At).Snapshot!;

        Assert.True(SimHubPrune.GameData(data).Length < data.Length / 3);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(full), System.Text.Json.JsonSerializer.Serialize(pruned));
    }

    private static SectorTimes Round(SectorTimes s)
        => new(R(s.S1), R(s.S2), R(s.S3));

    private static double? R(double? v) => v is { } x ? Math.Round(x, 3) : null;
}
