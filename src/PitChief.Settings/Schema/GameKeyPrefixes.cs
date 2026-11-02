namespace PitChief.Settings.Schema;

/// <summary>Which games a CrewChief setting belongs to, from the game token its key starts with.</summary>
/// <remarks>
/// Keys look like <c>acc_udp_data_port</c>, <c>f1_2019_udp_data_port</c> or <c>launch_acc</c>; a key without a known
/// game token (e.g. <c>enable_shared_memory</c>) belongs to every game.
/// </remarks>
public static class GameKeyPrefixes
{
    private static readonly string[] Assetto = ["ASSETTO_64BIT", "ASSETTO_32BIT", "ASSETTO_128CARS", "ASSETTO_PRO", "ASSETTO_64BIT_RALLY"];

    // Longest tokens first, so "ams2" wins over "ams" and "f1_2019" over "f1".
    private static readonly (string Token, string[] Games)[] Tokens =
    [
        ("race_remaster", ["RACE_REMASTER"]),
        ("dirt_rally_2", ["DIRT_2"]),
        ("dirt_rally", ["DIRT"]),
        ("f1_2018", ["F1_2018"]),
        ("f1_2019", ["F1_2019"]),
        ("f1_2020", ["F1_2020"]),
        ("f1_2021", ["F1_2021"]),
        ("f1_2022", ["F1_2022"]),
        ("f1_2023", ["F1_2023"]),
        ("raceroom", ["RACE_ROOM"]),
        ("rfactor1", ["RF1"]),
        ("rfactor2", ["RF2"]),
        ("iracing", ["IRACING"]),
        ("pcars2", ["PCARS2", "PCARS2_NETWORK"]),
        ("pcars3", []),
        ("pcars32", ["PCARS_32BIT"]),
        ("pcars64", ["PCARS_64BIT"]),
        ("ftruck", ["FTRUCK"]),
        ("marcas", ["MARCAS"]),
        ("pcars", ["PCARS_64BIT", "PCARS_32BIT", "PCARS_NETWORK"]),
        ("dirt2", ["DIRT_2"]),
        ("ams2", ["AMS2", "AMS2_NETWORK"]),
        ("gtr2", ["GTR2"]),
        ("dirt", ["DIRT", "DIRT_2"]),
        ("acc", ["ACC"]),
        ("ace", ["ASSETTO_EVO"]),
        ("acs", Assetto),
        ("ams", ["AMS"]),
        ("asr", ["ASR"]),
        ("gsc", ["GSC"]),
        ("lmu", ["LMU"]),
        ("pmr", ["PMR"]),
        ("r3e", ["RACE_ROOM"]),
        ("rbr", ["RBR"]),
        ("rf1", ["RF1", "GSC", "MARCAS", "FTRUCK", "ASR"]),
        ("rf2", ["RF2"]),
        ("ac", Assetto),
        ("f1", ["F1_2018", "F1_2019", "F1_2020", "F1_2021", "F1_2022", "F1_2023"]),
    ];

    /// <summary>The game token at the start of <paramref name="key"/> (after an optional <c>launch_</c>), or null.</summary>
    public static string? TokenOf(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var rest = key.StartsWith("launch_", StringComparison.Ordinal) ? key["launch_".Length..] : key;
        foreach (var (token, _) in Tokens)
        {
            if (rest == token || rest.StartsWith(token + "_", StringComparison.Ordinal)) return token;
        }

        return null;
    }

    /// <summary>Game ids for <paramref name="key"/>; empty means every game.</summary>
    public static IReadOnlyList<string> GamesFor(string key)
    {
        var token = TokenOf(key);
        return token is null ? [] : Tokens.First(t => t.Token == token).Games;
    }
}
