namespace PitChief.Core;

public sealed record GameInfo(string Id, string DisplayName);

/// <summary>Games accepted by the CrewChief <c>-game</c> command-line switch.</summary>
public static class GameCatalog
{
    public static IReadOnlyList<GameInfo> All { get; } =
    [
        new("ACC", "Assetto Corsa Competizione"),
        new("AMS", "Automobilista"),
        new("AMS2", "Automobilista 2"),
        new("AMS2_NETWORK", "Automobilista 2 (network data)"),
        new("ASR", "ASR"),
        new("ASSETTO_64BIT", "Assetto Corsa (64-bit)"),
        new("ASSETTO_32BIT", "Assetto Corsa (32-bit)"),
        new("ASSETTO_128CARS", "Assetto Corsa (128 cars)"),
        new("ASSETTO_PRO", "Assetto Corsa (Pro)"),
        new("ASSETTO_EVO", "Assetto Corsa EVO"),
        new("F1_2018", "F1 2018"),
        new("F1_2019", "F1 2019"),
        new("F1_2020", "F1 2020"),
        new("F1_2021", "F1 2021"),
        new("F1_2022", "F1 22"),
        new("F1_2023", "F1 23"),
        new("FTRUCK", "Formula Truck"),
        new("GSC", "Game Stock Car"),
        new("GTR2", "GTR 2"),
        new("IRACING", "iRacing"),
        new("LMU", "Le Mans Ultimate"),
        new("MARCAS", "Marcas"),
        new("PCARS2", "Project CARS 2"),
        new("PCARS2_NETWORK", "Project CARS 2 (network data)"),
        new("PCARS_64BIT", "Project CARS (64-bit)"),
        new("PCARS_32BIT", "Project CARS (32-bit)"),
        new("PCARS_NETWORK", "Project CARS (network data)"),
        new("PMR", "Project Motor Racing"),
        new("RACE_ROOM", "RaceRoom Racing Experience"),
        new("RACE_REMASTER", "Race Remaster"),
        new("RF1", "rFactor 1"),
        new("RF2", "rFactor 2"),
        new("ASSETTO_64BIT_RALLY", "Assetto Corsa (64-bit, rally)"),
        new("DIRT", "DiRT Rally"),
        new("DIRT_2", "DiRT Rally 2.0"),
        new("RBR", "Richard Burns Rally"),
    ];

    public static GameInfo? Find(string id)
        => All.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.Ordinal));
}
