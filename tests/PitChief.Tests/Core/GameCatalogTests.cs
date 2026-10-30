using PitChief.Core;

namespace PitChief.Tests.Core;

public sealed class GameCatalogTests
{
    [Fact]
    public void Catalog_ids_are_unique_and_contain_known_games()
    {
        var ids = GameCatalog.All.Select(g => g.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        foreach (var known in new[] { "LMU", "ASSETTO_64BIT", "ACC", "IRACING", "RF2", "RACE_ROOM", "AMS2" })
            Assert.Contains(known, ids);
    }

    [Fact]
    public void Find_returns_game_by_id_and_null_for_unknown()
    {
        Assert.Equal("Le Mans Ultimate", GameCatalog.Find("LMU")?.DisplayName);
        Assert.Null(GameCatalog.Find("NOPE"));
    }

    [Fact]
    public void Every_game_has_a_display_name()
        => Assert.All(GameCatalog.All, g => Assert.False(string.IsNullOrWhiteSpace(g.DisplayName)));
}
