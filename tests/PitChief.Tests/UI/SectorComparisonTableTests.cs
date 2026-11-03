using Bunit;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Storage;
using PitChief.UI.Components;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The sector comparison table: in Standings (live) and on the Telemetry page (saved session).</summary>
[Collection(UiCollection.Name)]
public sealed class SectorComparisonTableTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private static readonly SessionKey Key = new("Bart", 1000, "AC", "Monza", "Mazda MX5 Cup", "Race");
    private readonly UiTestContext _ctx = new();

    public SectorComparisonTableTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    public void Dispose() => _ctx.Dispose();

    private static IReadOnlyList<SectorComparisonRow> Rows() => SectorComparison.Build(
    [
        new DriverLaps("Bart", "Bart", true, [new DriverLap(2, 61.9, new SectorTimes(23.3, 18.6, 20.0), FieldLapFlags.None)]),
        new DriverLaps("Frison", "Frison", false, [new DriverLap(2, 60.6, new SectorTimes(22.5, 18.1, null), FieldLapFlags.None)]),
    ]);

    [Fact]
    public void Table_shows_differences_to_the_player_and_dashes_for_missing()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<SectorComparisonTable>(p => p
            .Add(x => x.Rows, Rows())
            .Add(x => x.Available, [("Bart", "Bart"), ("Frison", "Frison")]));

        var s1 = cut.FindAll("tr.best-s1 td");
        Assert.Contains("22.500", s1[1].TextContent);
        Assert.Contains("−0,800", s1[1].QuerySelector(".diff")!.TextContent);
        Assert.Contains("sector-session-best", s1[1].QuerySelector(".value")!.ClassList);
        Assert.Contains("—", cut.FindAll("tr.best-s3 td")[1].TextContent);
        Assert.Contains("—", cut.FindAll("tr.theoretical td")[1].TextContent);
        Assert.Contains("1:01.900", cut.FindAll("tr.theoretical td")[0].TextContent);
    }

    [Fact]
    public void Standings_compare_tab_follows_the_field_service()
    {
        DriverState Car(string key, int position, bool player = false) => new() { Key = key, Name = key, Position = position, BestLap = 60 + position, IsPlayer = player };
        FieldLap Lap(DriverState d, int n, double t) => new(Key, d, n, t, new SectorTimes(20, 20, t - 40), null, FieldLapFlags.None, []);
        StandingsRow Row(DriverState d, params FieldLap[] laps) => new(d, SectorTimes.Empty, SectorTimes.Empty, SectorTimes.Empty,
            (SectorShade.None, SectorShade.None, SectorShade.None), null, 0, laps);
        var frison = Car("Frison", 1);
        var me = Car("Bart", 2, player: true);
        _ctx.Activate();
        _ctx.RaceStream.Current = new PitChief.Bridge.State.RaceState(Key, PitChief.Bridge.State.FuelEstimate.None, At, null, InSession: true);
        _ctx.Field.Current = new StandingsView(Key, [Row(frison, Lap(frison, 2, 60.6)), Row(me, Lap(me, 2, 61.9))], SectorTimes.Empty, 60.6);
        var cut = _ctx.RenderWithServices<Standings>();

        cut.Find("#standings-tab-compare").Click();

        var heads = cut.FindAll("#sector-comparison thead select");
        Assert.Equal(2, heads.Count);
        Assert.Contains("1:00.600", cut.Find("#sector-comparison tr.best-lap").TextContent);

        _ctx.Field.Current = new StandingsView(Key, [Row(frison, Lap(frison, 2, 60.6), Lap(frison, 3, 60.2)), Row(me, Lap(me, 2, 61.9))], SectorTimes.Empty, 60.2);
        cut.WaitForAssertion(() => Assert.Contains("1:00.200", cut.Find("#sector-comparison tr.best-lap").TextContent));
    }

    [Fact]
    public void Saved_session_card_lists_player_and_rivals_and_a_click_sets_b()
    {
        var s = _ctx.TelemetryStore;
        s.Sessions.Add(new StoredSession(1, "AC", "Monza", "Mazda MX5 Cup", "Race", "Bart", At.AddMinutes(-30), At, 2, 61.9));
        s.Laps[10] = new StoredLap(10, 1, 2, 61.9, true, false, 1.0, At) { Sectors = new SectorTimes(23.3, 18.6, 20.0) };
        s.Points[10] = [.. Enumerable.Range(0, 500).Select(i => new PitChief.Telemetry.Laps.LapPoint(i * 6, i * 0.124f, 170, 1, 0, 3, 0,
            (float)(500 * Math.Cos(i / 500.0 * 2 * Math.PI)), (float)(500 * Math.Sin(i / 500.0 * 2 * Math.PI))))];
        s.Record = s.Laps[10];
        var driver = new StoredDriver(5, 1, "Frison", "Frison", "7", "ks_mazda_mx5_cup", null);
        var fieldLap = new StoredFieldLap(50, 5, 2, 60.6, new SectorTimes(22.5, 18.1, 20.0), null, FieldLapFlags.None, At);
        s.TrackFieldLaps.Add(new TrackFieldLap(driver, fieldLap, At));
        s.SavedDrivers[1] = [driver];
        s.SavedFieldLaps[5] = [fieldLap];
        s.FieldPaths[50] = [.. Enumerable.Range(0, 501).Select(i => new FieldSample(i * 6f, (float)(i * 60.6 / 500),
            (float)(501 * Math.Cos(i / 500.0 * 2 * Math.PI)), (float)(501 * Math.Sin(i / 500.0 * 2 * Math.PI)), 50f))];
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<TelemetryPage>();
        cut.WaitForElement("[data-session-id='1']").Click();
        cut.WaitForElement("[data-lap-id='10']").Click();

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("#saved-sector-comparison thead select").Count));
        cut.InvokeAsync(() => cut.Find("#saved-sector-comparison .lap-pick[data-lap='2']").Click());

        cut.WaitForElement("#rival-line-note");
        cut.WaitForAssertion(() => Assert.Contains("Frison", cut.Find("#compare-b-label").TextContent));
    }

    [Fact]
    public void A_new_session_brings_the_default_drivers_back()
    {
        // Review: picked drivers stayed frozen; in a new field none matched and the table had no columns to recover from.
        DriverState Car(string key, int position, bool player = false) => new() { Key = key, Name = key, Position = position, BestLap = 60 + position, IsPlayer = player };
        StandingsRow Row(DriverState d) => new(d, SectorTimes.Empty, SectorTimes.Empty, SectorTimes.Empty,
            (SectorShade.None, SectorShade.None, SectorShade.None), null, 0, []);
        _ctx.Activate();
        _ctx.RaceStream.Current = new PitChief.Bridge.State.RaceState(Key, PitChief.Bridge.State.FuelEstimate.None, At, null, InSession: true);
        _ctx.Field.Current = new StandingsView(Key, [Row(Car("Frison", 1)), Row(Car("Bart", 2, player: true)), Row(Car("Fabre", 3))], SectorTimes.Empty, 61);
        var cut = _ctx.RenderWithServices<Standings>();
        cut.Find("#standings-tab-compare").Click();
        cut.FindAll("#sector-comparison thead select")[1].Change("Fabre");

        var next = Key with { SessionStartUnix = 9000 };
        _ctx.Field.Current = new StandingsView(next, [Row(Car("Nowak", 1)), Row(Car("Bart2", 2, player: true))], SectorTimes.Empty, 61);

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll("#sector-comparison thead select").Count));
    }

    [Fact]
    public void A_faster_rival_is_red_like_in_the_rival_list()
    {
        // Final review: the rival list shows a faster rival in red (bad for me); the table showed it green.
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<SectorComparisonTable>(p => p
            .Add(x => x.Rows, Rows())
            .Add(x => x.Available, [("Bart", "Bart"), ("Frison", "Frison")]));

        Assert.Contains("loss", cut.FindAll("tr.best-s1 td")[1].QuerySelector(".diff")!.ClassList);   // Frison 22.5 against my 23.3
    }
}
