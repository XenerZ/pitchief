using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Field;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The "Wyniki" page: the live standings of the whole field.</summary>
[Collection(UiCollection.Name)]
public sealed class StandingsPageTests : IDisposable
{
    private static readonly SessionKey Key = new("Bart", 1000, "LMU", "COTA", "Porsche 963", "Race");
    private static readonly DateTimeOffset At = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly (SectorShade, SectorShade, SectorShade) NoShades = (SectorShade.None, SectorShade.None, SectorShade.None);

    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static DriverState Driver(string name, int position, string carClass = "GT3", bool player = false) => new()
    {
        Key = name, Name = name, Position = position, Number = (position * 10).ToString(), Car = "Car " + name, CarClass = carClass,
        IsPlayer = player, Lap = 5, GapToLeader = (position - 1) * 1.5, LastLap = 120 + position, BestLap = 119 + position,
        StartPosition = position + 1, Tyre = "Medium",
    };

    private static StandingsRow Row(DriverState d, SectorTimes? current = null, SectorTimes? last = null,
        (SectorShade, SectorShade, SectorShade)? shades = null, IReadOnlyList<FieldLap>? laps = null)
        => new(d, current ?? SectorTimes.Empty, last ?? SectorTimes.Empty, SectorTimes.Empty, shades ?? NoShades,
            d.Position > 1 ? 1.5 : null, (d.StartPosition ?? 0) - (d.Position ?? 0), laps ?? []);

    private IRenderedComponent<Standings> Render(params StandingsRow[] rows)
    {
        _ctx.RaceStream.Current = new RaceState(Key, FuelEstimate.None, At, InSession: rows.Length > 0);
        _ctx.Field.Current = new StandingsView(rows.Length > 0 ? Key : null, rows, SectorTimes.Empty, 120);
        return _ctx.RenderWithServices<Standings>();
    }

    [Fact]
    public void Standings_list_every_driver_in_position_order()
    {
        var cut = Render(Row(Driver("Anna", 1)), Row(Driver("Bart", 2, player: true)), Row(Driver("Cezary", 3)));

        var rows = cut.FindAll("#standings tbody tr.driver-row");
        Assert.Equal(3, rows.Count);
        Assert.Equal(["Anna", "Bart", "Cezary"], rows.Select(r => r.QuerySelector(".name")!.TextContent.Trim()));
        Assert.Equal("1", rows[0].QuerySelector(".pos")!.TextContent.Trim());
        Assert.Contains("2:01.000", rows[0].TextContent);   // last lap
        Assert.Contains("+1,500", rows[1].QuerySelector(".to-leader")!.TextContent);
        Assert.Contains("gain", rows[2].QuerySelector(".gained")!.ClassList);
        // Smoke test: the gap to the car ahead (what the game shows) comes first and says what it is.
        var headers = cut.FindAll("#standings thead th").Select(h => h.TextContent.Trim()).ToList();
        Assert.True(headers.IndexOf("Do auta przed") >= 0 && headers.IndexOf("Do auta przed") < headers.IndexOf("Do lidera"));
        Assert.Equal("+1,500", rows[1].QuerySelector(".interval")!.TextContent.Trim());
    }

    [Fact]
    public void Player_row_is_highlighted()
    {
        var cut = Render(Row(Driver("Anna", 1)), Row(Driver("Bart", 2, player: true)));

        var me = cut.Find("#standings tr.me");
        Assert.Contains("Bart", me.TextContent);
        Assert.Single(cut.FindAll("#standings tr.me"));
    }

    [Fact]
    public void Sectors_are_coloured_by_shade()
    {
        var last = new SectorTimes(36.237, 48.897, 44.507);
        var cut = Render(Row(Driver("Anna", 1), last: last,
            shades: (SectorShade.SessionBest, SectorShade.PersonalBest, SectorShade.Slower)));

        var cells = cut.FindAll("#standings tr.driver-row td.sector");
        Assert.Equal(["36.237", "48.897", "44.507"], cells.Select(c => c.TextContent.Trim()));
        Assert.Contains("sector-session-best", cells[0].ClassList);
        Assert.Contains("sector-personal-best", cells[1].ClassList);
        Assert.Contains("sector-slower", cells[2].ClassList);
    }

    [Fact]
    public void Class_filter_appears_only_for_multiclass_sessions()
    {
        var single = Render(Row(Driver("Anna", 1)), Row(Driver("Bart", 2)));
        Assert.Empty(single.FindAll("#class-filter"));
        single.Dispose();

        var cut = Render(Row(Driver("Anna", 1, "Hypercar")), Row(Driver("Bart", 2, "GT3")), Row(Driver("Cezary", 3, "GT3")));
        cut.Find("#class-filter").Change("GT3");

        Assert.Equal(["Bart", "Cezary"], cut.FindAll("#standings tr.driver-row .name").Select(n => n.TextContent.Trim()));
    }

    [Fact]
    public void Clicking_a_driver_shows_their_laps()
    {
        var anna = Driver("Anna", 1);
        var laps = new[]
        {
            new FieldLap(Key, anna, 3, 121.25, new SectorTimes(40, 41, 40.25), null, FieldLapFlags.OutLap, []),
            new FieldLap(Key, anna, 4, 120.5, new SectorTimes(40, 40.5, 40), null, FieldLapFlags.None, []),
        };
        var cut = Render(Row(anna, laps: laps), Row(Driver("Bart", 2)));
        Assert.Empty(cut.FindAll(".driver-laps"));

        cut.Find("#standings tr.driver-row").Click();

        var list = cut.Find(".driver-laps");
        var lapRows = list.QuerySelectorAll("tbody > tr");   // newest first
        Assert.Equal(2, lapRows.Length);
        Assert.Contains("40.500", lapRows[0].TextContent);
        Assert.Contains("2:01.250", lapRows[1].TextContent);
        Assert.Contains("wyjazdowe", lapRows[1].TextContent);

        cut.Find("#standings tr.driver-row").Click();
        Assert.Empty(cut.FindAll(".driver-laps"));
    }

    [Fact]
    public void Without_data_shows_waiting()
    {
        var cut = Render();

        Assert.NotNull(cut.Find("#standings-waiting"));
        Assert.Empty(cut.FindAll("#standings tbody tr"));
    }

    [Fact]
    public void Nav_menu_links_to_standings()
    {
        _ = _ctx.State; // registers the services before the navigation manager is read
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("standings");
        var cut = _ctx.RenderWithServices<NavMenu>();

        var link = cut.Find("a.nav-link[href='standings']");
        Assert.Contains("active", link.ClassList);
        Assert.Equal("Wyniki", link.GetAttribute("aria-label"));
        Assert.Equal(["", "live", "standings", "telemetry", "settings", "diagnostics"], cut.FindAll("a").Select(a => a.GetAttribute("href")));
    }
}
