using Bunit;
using PitChief.Core.Race;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;
using PitChief.Telemetry.Track;
using PitChief.UI.Components;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The Telemetry page's racing line comparison (S3a): B tabs Mine / Rivals / Fastest, map, mini-sectors, charts sync.</summary>
[Collection(UiCollection.Name)]
public sealed class TelemetryRacingLineTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);
    private readonly UiTestContext _ctx = new();
    private long _nextFieldLap = 900;

    public TelemetryRacingLineTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    public void Dispose() => _ctx.Dispose();

    private string Text(string key) => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<PitChief.UI.Texts>(_ctx.Services)[key];

    /// <summary>5000 m on a circle, 10 m per point.</summary>
    private static IReadOnlyList<LapPoint> Points(float secondsPerPoint = 0.17f)
        => [.. Enumerable.Range(0, 500).Select(i =>
        {
            var a = i / 500.0 * 2 * Math.PI;
            return new LapPoint(i * 10, i * secondsPerPoint, 150, 1, 0.3f, 4, 0, (float)(100 * Math.Cos(a)), (float)(100 * Math.Sin(a)));
        })];

    private void Seed(bool rivals = true)
    {
        var s = _ctx.TelemetryStore;
        s.Sessions.Add(new StoredSession(1, "AC", "Monza", "Mazda MX5 Cup", "Race", "Bart", At.AddMinutes(-30), At, 2, 84.0));
        s.Laps[10] = new StoredLap(10, 1, 1, 85.0, true, false, 1.0, At);
        s.Laps[11] = new StoredLap(11, 1, 2, 84.0, true, false, 1.0, At);
        s.Points[10] = Points(0.171f);
        s.Points[11] = Points(0.169f);
        s.Record = s.Laps[11];
        s.Track = (5000, [new Corner(1, 100, 80, 120), new Corner(2, 300, 280, 320)]);
        if (!rivals) return;
        Rival("Frison", "ks_mazda_mx5_cup", 83.0);
        Rival("Fabre", "ks_mazda_mx5_cup", 83.6);
    }

    private void Rival(string name, string car, double time)
    {
        var id = _nextFieldLap++;
        var driver = new StoredDriver(id, 1, name, name, "7", car, null);
        _ctx.TelemetryStore.TrackFieldLaps.Add(new TrackFieldLap(driver,
            new StoredFieldLap(id, id, 2, time, new SectorTimes(27, 28, time - 55), null, FieldLapFlags.None, At), At));
        _ctx.TelemetryStore.FieldPaths[id] = [.. Enumerable.Range(0, 501).Select(i =>
        {
            var a = i / 500.0 * 2 * Math.PI;
            return new FieldSample(i * 10f, (float)(i * time / 500), (float)(101 * Math.Cos(a)), (float)(101 * Math.Sin(a)), 50f);
        })];
    }

    private IRenderedComponent<TelemetryPage> RenderWithLapA(long lap = 10)
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<TelemetryPage>();
        cut.WaitForElement("[data-session-id='1']").Click();
        cut.WaitForElement($"[data-lap-id='{lap}']").Click();
        cut.WaitForElement("#racing-line-card .line-b");
        cut.WaitForElements(".mini-sector-row");
        return cut;
    }

    [Fact]
    public void Without_a_current_corner_map_the_corners_come_from_lap_A()
    {
        // The store has no map of the current detector version (an old one is not returned): detect on lap A.
        Seed();
        _ctx.TelemetryStore.Track = (5000, null);
        foreach (var id in new long[] { 10, 11 })
            _ctx.TelemetryStore.Points[id] = [.. _ctx.TelemetryStore.Points[id].Select((p, i) =>
                p with { SpeedKmh = 150f - 60f * Math.Max(0f, 1f - Math.Abs(i - 200) / 20f) })];

        var cut = RenderWithLapA();

        var row = cut.WaitForElement("#corner-table .corner-row");
        Assert.Equal("1", row.GetAttribute("data-corner"));
    }

    [Fact]
    public void Racing_line_card_is_first_and_spans_the_full_width()
    {
        // User 2026-11-04: the map on top of the comparison, across the whole window.
        Seed();
        var cut = RenderWithLapA();

        var card = cut.Find("#racing-line-card");
        Assert.Contains("wide", card.ClassList);
        Assert.Null(card.Closest(".telemetry-grid"));
        Assert.True(cut.Markup.IndexOf("id=\"racing-line-card\"", StringComparison.Ordinal) < cut.Markup.IndexOf("id=\"lap-charts\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Optimal_tab_shows_the_summary_and_mini_sector_sources()
    {
        Seed();
        var cut = RenderWithLapA();

        cut.InvokeAsync(() => cut.Find("#ref-tab-optimal").Click());

        var summary = cut.WaitForElement("#optimal-summary");
        // Rivals of the same car take part (Frison 83.0): the optimal is faster than the player's best 84.0, potential negative.
        Assert.Matches(@"1:2[0-3]\.\d{3} · .*−\d", summary.TextContent);
        cut.WaitForAssertion(() => Assert.Equal(MiniSectors.Count, cut.FindAll(".mini-sector-source").Count));
    }

    [Fact]
    public void There_is_no_ai_line_tab()
    {
        Seed();
        var cut = RenderWithLapA();

        Assert.Empty(cut.FindAll("#ref-tab-ai"));
        Assert.False(cut.Find("#ref-tab-optimal").HasAttribute("disabled"));
    }

    [Fact]
    public void Track_edges_from_the_track_data_reach_the_map()
    {
        Seed();
        var line = Points().Select(p => new TrackPoint(p.Distance, p.X, p.Z)).ToList();
        var edge = Points().Select(p => new EdgePoint(p.X * 1.05f, p.Z * 1.05f)).ToList();
        _ctx.TrackData.Data = new TrackData(new TrackGeometry(line, edge, edge, 5000, TrackGeometrySource.Laps), null, false);

        var cut = RenderWithLapA();

        Assert.Equal(2, cut.FindAll("#racing-line-card .track-edge").Count);
    }

    [Fact]
    public void Ideal_line_button_appears_with_the_ideal_and_does_not_relay_the_map_out()
    {
        Seed();
        var ideal = new ComparableLap(ComparableSource.Ideal, 0, 0, "Ideal", "Mazda MX5 Cup", null, 0, 80.5, SectorTimes.Empty, true, Points(0.161f));
        _ctx.IdealLine.Result = new PitChief.Telemetry.Ideal.IdealResult(
            new PitChief.Telemetry.Ideal.IdealLap(ideal, new PitChief.Telemetry.Ideal.IdealSummary(80.5, PitChief.Telemetry.Ideal.PerformanceSource.Measured, 4)), null);
        var cut = RenderWithLapA();
        cut.WaitForElement("#map-ideal-toggle");
        var map = cut.FindComponent<RacingLineMap>();
        var builds = map.Instance.LayoutBuilds;

        for (var i = 0; i < 5; i++) cut.Render();

        Assert.Equal(builds, map.Instance.LayoutBuilds);
    }

    [Fact]
    public void Coach_card_comes_right_after_the_map()
    {
        Seed();
        var cut = RenderWithLapA();

        var coach = cut.WaitForElement("#coach-card");
        Assert.Equal("racing-line-card", coach.PreviousElementSibling?.Id);
    }

    [Fact]
    public void Ideal_tab_is_disabled_without_track_edges()
    {
        Seed();   // FakeIdealLineService: NoEdges by default
        var cut = RenderWithLapA();

        var tab = cut.Find("#ref-tab-ideal");
        Assert.True(tab.HasAttribute("disabled"));
        Assert.False(string.IsNullOrEmpty(tab.GetAttribute("title")));
    }

    [Fact]
    public void Ideal_tab_compares_with_the_ideal_lap()
    {
        Seed();
        var ideal = new ComparableLap(ComparableSource.Ideal, 0, 0, "Ideal", "Mazda MX5 Cup", null, 0, 80.5, SectorTimes.Empty, true, Points(0.161f));
        _ctx.IdealLine.Result = new PitChief.Telemetry.Ideal.IdealResult(
            new PitChief.Telemetry.Ideal.IdealLap(ideal, new PitChief.Telemetry.Ideal.IdealSummary(80.5, PitChief.Telemetry.Ideal.PerformanceSource.Estimated, 2)), null);
        var cut = RenderWithLapA();

        cut.WaitForAssertion(() => Assert.False(cut.Find("#ref-tab-ideal").HasAttribute("disabled")));
        cut.InvokeAsync(() => cut.Find("#ref-tab-ideal").Click());

        var summary = cut.WaitForElement("#ideal-summary");
        Assert.Contains("1:20.500", summary.TextContent);
        Assert.Contains(Text("IdealEstimated"), summary.TextContent);
        cut.WaitForAssertion(() => Assert.Contains(Text("RefTabIdeal"), cut.Find("#map-show-b").TextContent));
        Assert.NotEmpty(cut.FindAll("#racing-line-card .line-b"));
    }

    [Fact]
    public void Mine_tab_is_the_default_with_the_existing_choice()
    {
        Seed();
        var cut = RenderWithLapA();

        Assert.Contains("active", cut.Find("#ref-tab-mine").ClassList);
        Assert.NotNull(cut.Find("#ref-b"));
        Assert.Empty(cut.FindAll("#rival-line-note"));
    }

    [Fact]
    public void Rivals_tab_lists_each_driver_with_time_car_and_gap()
    {
        Seed();
        var cut = RenderWithLapA();

        cut.InvokeAsync(() => cut.Find("#ref-tab-rivals").Click());

        var rows = cut.WaitForElements(".rival-row");
        Assert.Equal(["Frison", "Fabre"], rows.Select(r => r.QuerySelector(".rival-name")!.TextContent.Trim()));
        Assert.Contains("1:23.000", rows[0].TextContent);
        Assert.Contains("ks_mazda_mx5_cup", rows[0].TextContent);
        Assert.Contains("−2,000", rows[0].QuerySelector(".rival-gap")!.TextContent);   // 83.0 against A's 85.0
    }

    [Fact]
    public void Picking_a_rival_shows_both_lines_and_the_rival_note()
    {
        Seed();
        var cut = RenderWithLapA();
        cut.InvokeAsync(() => cut.Find("#ref-tab-rivals").Click());
        cut.WaitForElements(".rival-row");

        cut.InvokeAsync(() => cut.FindAll(".rival-row")[1].Click());

        cut.WaitForElement("#rival-line-note");
        cut.WaitForAssertion(() => Assert.Contains("Fabre", cut.Find("#compare-b-label").TextContent));
        Assert.Contains("Fabre", cut.Find("#compare-b-label").TextContent);
        Assert.NotEmpty(cut.FindAll("#racing-line-card .line-a"));
        Assert.NotEmpty(cut.FindAll("#racing-line-card .line-b"));
        Assert.Equal(MiniSectors.Count, cut.FindAll(".mini-sector-row").Count);
    }

    [Fact]
    public void Fastest_tab_picks_the_quickest_lap()
    {
        Seed();
        var cut = RenderWithLapA();

        cut.InvokeAsync(() => cut.Find("#ref-tab-fastest").Click());

        cut.WaitForAssertion(() => Assert.Contains("Frison", cut.Find("#compare-b-label").TextContent));
        cut.WaitForElement("#rival-line-note");
    }

    [Fact]
    public void Tabs_without_laps_are_disabled_with_a_hint()
    {
        Seed(rivals: false);
        var cut = RenderWithLapA();

        var rivals = cut.Find("#ref-tab-rivals");
        Assert.True(rivals.HasAttribute("disabled"));
        Assert.False(string.IsNullOrEmpty(rivals.GetAttribute("title")));
    }

    [Fact]
    public void Mini_sector_row_click_zooms_map_and_charts()
    {
        Seed();
        var cut = RenderWithLapA();

        cut.InvokeAsync(() => cut.Find(".mini-sector-row[data-index='2']").Click());

        cut.WaitForAssertion(() => Assert.Equal((500.0, 750.0), cut.FindComponent<RacingLineMap>().Instance.Range));
        cut.WaitForAssertion(() => Assert.Contains(_ctx.JSInterop.Invocations["pitchiefCharts.setRange"],
            i => i.Arguments.Count == 3 && Convert.ToDouble(i.Arguments[1]) == 500 && Convert.ToDouble(i.Arguments[2]) == 750));
    }

    [Fact]
    public void Hovering_the_charts_does_not_move_the_position()
    {
        // User 2026-11-04: the position stays where it is until it is played or dragged with the slider.
        Seed();
        var cut = RenderWithLapA();
        var before = cut.FindComponent<RacingLineMap>().Instance.CursorTime;

        cut.InvokeAsync(() => cut.FindComponent<LapCharts>().Instance.OnChartCursor(1200));

        Assert.Equal(before, cut.FindComponent<RacingLineMap>().Instance.CursorTime);
    }

    [Fact]
    public void Slider_moves_both_dots_and_the_charts_cursor()
    {
        Seed();
        var cut = RenderWithLapA();

        cut.Find("#player-slider").Input("20");

        Assert.Equal(20, cut.FindComponent<RacingLineMap>().Instance.CursorTime);
        Assert.Single(cut.FindAll("#racing-line-card .cursor-a"));
        Assert.Single(cut.FindAll("#racing-line-card .cursor-b"));
        Assert.Contains(_ctx.JSInterop.Invocations["pitchiefCharts.setCursor"], i => Math.Abs(Convert.ToDouble(i.Arguments[1]) - 20 / 0.171 * 10) < 15);
    }

    [Fact]
    public void Corner_row_click_moves_the_position_to_its_apex()
    {
        Seed();
        var cut = RenderWithLapA();

        cut.InvokeAsync(() => cut.Find("#corner-table .corner-row[data-corner='1']").Click());

        cut.WaitForAssertion(() => Assert.Equal(100 * 0.171, cut.FindComponent<RacingLineMap>().Instance.CursorTime!.Value, 2));
    }

    [Fact]
    public void Changing_b_resets_the_zoom()
    {
        Seed();
        var cut = RenderWithLapA();
        cut.InvokeAsync(() => cut.Find(".mini-sector-row[data-index='2']").Click());
        cut.WaitForAssertion(() => Assert.NotNull(cut.FindComponent<RacingLineMap>().Instance.Range));

        cut.InvokeAsync(() => cut.Find("#ref-tab-rivals").Click());

        cut.WaitForElement("#rival-line-note");
        cut.WaitForAssertion(() => Assert.Null(cut.FindComponent<RacingLineMap>().Instance.Range));
    }

    [Fact]
    public void The_live_reference_b_button_is_only_for_a_b_from_mine()
    {
        // Final review: with a rival as B the button still offered (and set) the Mine tab's lap.
        Seed();
        _ctx.TelemetryStore.Sessions[0] = _ctx.TelemetryStore.Sessions[0] with { LapCount = 3 };
        _ctx.TelemetryStore.Laps[12] = new StoredLap(12, 1, 3, 84.5, true, false, 1.0, At);
        _ctx.TelemetryStore.Points[12] = Points(0.168f);
        var cut = RenderWithLapA();
        cut.InvokeAsync(() => cut.Find("#ref-b").Change("lap:12"));
        cut.WaitForElement("#live-ref-b");

        cut.InvokeAsync(() => cut.Find("#ref-tab-rivals").Click());

        cut.WaitForElement("#rival-line-note");
        Assert.Empty(cut.FindAll("#live-ref-b"));
    }

    [Fact]
    public void A_failing_rival_read_keeps_the_own_lap_comparison()
    {
        // Final review: the new reads shared a try with the Mine options; a failure there hid every comparison.
        Seed();
        _ctx.TelemetryStore.TrackFieldLapsFailure = () => new InvalidOperationException("database unavailable");

        var cut = RenderWithLapA();

        Assert.NotEmpty(cut.FindAll("#racing-line-card .line-b"));
        Assert.True(cut.Find("#ref-tab-rivals").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("#telemetry-error"));
    }
}
