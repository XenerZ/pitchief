using Bunit;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The "Telemetria" page: sessions, laps, A/B choice, uPlot charts, the corner table and the loss-coloured map.</summary>
[Collection(UiCollection.Name)]
public sealed class TelemetryPageTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly UiTestContext _ctx = new();

    public TelemetryPageTests() => _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

    public void Dispose() => _ctx.Dispose();

    private static StoredSession Session(long id, string track, DateTimeOffset lastLap, int laps = 3, double? best = 83.5, string car = "Porsche 963")
        => new(id, "LMU", track, car, "Practice", "Me", lastLap.AddMinutes(-30), lastLap, laps, best);

    private static StoredLap Lap(long id, long session, int number, double time, bool valid = true, bool pit = false)
        => new(id, session, number, time, valid, pit, 1.0, At);

    /// <summary>A circular lap; <paramref name="extraPerPoint"/> makes it slower than the base lap, so the delta grows.</summary>
    private static IReadOnlyList<LapPoint> Points(float extraPerPoint = 0, float brake = 0.5f)
        => [.. Enumerable.Range(0, 500).Select(i =>
        {
            var a = i / 500.0 * 2 * Math.PI;
            return new LapPoint(i * 10, i * (0.17f + extraPerPoint), 150, 1, brake, 4, 0,
                (float)(100 * Math.Cos(a)), (float)(100 * Math.Sin(a)));
        })];

    private static IReadOnlyList<Corner> Corners => [new Corner(1, 100, 80, 120), new Corner(2, 300, 280, 320), new Corner(3, 450, 430, 470)];

    /// <summary>Two sessions on the same track and car (1: older, 2: newer) and one on another track.</summary>
    private void Seed()
    {
        var s = _ctx.TelemetryStore;
        s.Sessions.AddRange([
            Session(1, "Le Mans", At.AddHours(-2), 3, 83.5),
            Session(2, "Le Mans", At, 2, 82.9),
            Session(3, "Monza", At.AddHours(-1), 1, 90.1),
        ]);
        s.Laps[10] = Lap(10, 1, 1, 85.0, valid: false);
        s.Laps[11] = Lap(11, 1, 2, 83.5);
        s.Laps[12] = Lap(12, 1, 3, 90.0, pit: true);
        s.Laps[20] = Lap(20, 2, 1, 82.9);
        s.Laps[21] = Lap(21, 2, 2, 84.0);
        s.Laps[30] = Lap(30, 3, 1, 90.1);
        s.Record = s.Laps[20];
        foreach (var id in new long[] { 10, 11, 12, 21, 30 }) s.Points[id] = Points(0.001f);
        s.Points[20] = Points();
        s.Track = (5000, Corners);
    }

    private IRenderedComponent<TelemetryPage> RenderPage()
    {
        _ctx.Activate();
        return _ctx.RenderWithServices<TelemetryPage>();
    }

    private static void SelectSession(IRenderedComponent<TelemetryPage> cut, long id)
        => cut.WaitForElement($"[data-session-id='{id}']").Click();

    private static void SelectLapA(IRenderedComponent<TelemetryPage> cut, long id)
        => cut.WaitForElement($"[data-lap-id='{id}']").Click();

    [Fact]
    public void Lists_sessions_newest_first_with_best_time()
    {
        Seed();
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".session-item").Count));
        var items = cut.FindAll(".session-item");
        Assert.Equal(["2", "3", "1"], items.Select(i => i.GetAttribute("data-session-id") ?? "").ToArray());
        Assert.Contains("Le Mans", items[0].TextContent);
        Assert.Contains("Porsche 963", items[0].TextContent);
        Assert.Contains("LMU", items[0].TextContent);
        Assert.Contains("1:22.900", items[0].TextContent);
        Assert.Contains("2", items[0].QuerySelector(".session-laps")!.TextContent);
    }

    [Fact]
    public void Selecting_session_lists_its_laps_with_markers()
    {
        Seed();
        var cut = RenderPage();
        SelectSession(cut, 1);

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".lap-row").Count));
        Assert.Contains("lap-invalid", cut.Find("[data-lap-id='10']").InnerHtml);
        Assert.Contains("lap-pit", cut.Find("[data-lap-id='12']").InnerHtml);
        Assert.Contains("lap-best", cut.Find("[data-lap-id='11']").InnerHtml);
        Assert.DoesNotContain("lap-best", cut.Find("[data-lap-id='10']").InnerHtml);
        Assert.DoesNotContain("lap-best", cut.Find("[data-lap-id='12']").InnerHtml);
        Assert.Contains("1:23.500", cut.Find("[data-lap-id='11']").TextContent);
    }

    [Fact]
    public void Reference_options_include_session_best_record_and_any_lap_same_track_car()
    {
        Seed();
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 10);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#ref-b option")));
        var values = cut.FindAll("#ref-b option").Select(o => o.GetAttribute("value")).ToArray();
        Assert.Contains("session-best", values);
        Assert.Contains("record", values);
        // Laps of the same track and car from both sessions (not Monza, not pit laps, not A itself).
        Assert.Contains("lap:11", values);
        Assert.Contains("lap:20", values);
        Assert.Contains("lap:21", values);
        Assert.DoesNotContain("lap:30", values);
        Assert.DoesNotContain("lap:12", values);
        Assert.DoesNotContain("lap:10", values);
    }

    private int CursorCalls()
    {
        try { return _ctx.JSInterop.Invocations["pitchiefCharts.setCursor"].Count; }
        catch (KeyNotFoundException) { return 0; }
    }

    private IRenderedComponent<TelemetryPage> CompareLaps()
    {
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 11);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#ref-b option")));
        cut.Find("#ref-b").Change("record");
        return cut;
    }

    [Fact]
    public void Comparing_renders_charts_with_four_series()
    {
        Seed();
        var cut = CompareLaps();

        cut.WaitForAssertion(() => Assert.Equal(4, _ctx.JSInterop.Invocations["pitchiefCharts.render"].Count));
        var calls = _ctx.JSInterop.Invocations["pitchiefCharts.render"];
        var ids = calls.Select(c => (string)c.Arguments[0]!).ToArray();
        Assert.Equal(4, ids.Distinct().Count());
        Assert.Contains(ids, id => id.EndsWith("-delta"));
        Assert.Contains(ids, id => id.EndsWith("-speed"));
        Assert.Contains(ids, id => id.EndsWith("-throttle"));
        Assert.Contains(ids, id => id.EndsWith("-brake"));
        Assert.All(ids, id => Assert.NotEmpty(cut.FindAll("#" + id)));
    }

    [Fact]
    public void Corner_table_sorted_by_loss_and_click_moves_cursor()
    {
        Seed();
        var cut = CompareLaps();

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("#corner-table .corner-row").Count));
        var numbers = cut.FindAll("#corner-table .corner-row").Select(r => r.GetAttribute("data-corner")).ToArray();
        // The table follows the analyser's order (loss, descending).
        var expected = new LapAnalyzer().Compare(Points(0.001f), Points(), Corners).Corners
            .Select(c => c.Corner.Number.ToString()).ToArray();
        Assert.Equal(expected, numbers);

        var before = CursorCalls();
        cut.FindAll("#corner-table .corner-row")[0].Click();
        cut.WaitForAssertion(() => Assert.True(CursorCalls() > before));
        var apexOfFirst = Corners.Single(c => c.Number.ToString() == numbers[0]).ApexIndex;
        Assert.All(_ctx.JSInterop.Invocations["pitchiefCharts.setCursor"],
            c => Assert.Equal(apexOfFirst * 10.0, Convert.ToDouble(c.Arguments[1])));
    }

    [Fact]
    public void Track_map_is_coloured_by_loss_and_corner_click_moves_cursor()
    {
        Seed();
        var cut = CompareLaps();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#loss-map .track-map .loss-seg")));
        var before = CursorCalls();
        cut.Find("#loss-map .corner-mark").Click();
        cut.WaitForAssertion(() => Assert.True(CursorCalls() > before));
    }

    [Fact]
    public void New_lap_during_session_refreshes_list()
    {
        Seed();
        var cut = RenderPage();
        SelectSession(cut, 2);
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".lap-row").Count));

        _ctx.TelemetryStore.Laps[22] = Lap(22, 2, 3, 81.0);
        _ctx.TelemetryStore.Sessions[1] = Session(2, "Le Mans", At.AddMinutes(2), 3, 81.0);
        _ctx.Telemetry.LastSummary = new LapSummary(_ctx.TelemetryStore.Laps[22], 3, 81.0, null, [], []);
        _ctx.Telemetry.Raise();

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".lap-row").Count));
        Assert.Contains("1:21.000", cut.Find(".session-item[data-session-id='2']").TextContent);
    }

    [Fact]
    public void Store_error_shows_message()
    {
        Seed();
        _ctx.TelemetryStore.LastError = "Baza uszkodzona";
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Contains("Baza uszkodzona", cut.Find("#telemetry-error").TextContent));
    }

    [Fact]
    public void Failed_read_shows_message_instead_of_throwing()
    {
        Seed();
        _ctx.TelemetryStore.FailSessionReads = true;
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#telemetry-error")));
    }

    [Fact]
    public async Task Disposing_destroys_the_charts()
    {
        Seed();
        var cut = CompareLaps();
        cut.WaitForAssertion(() => Assert.Equal(4, _ctx.JSInterop.Invocations["pitchiefCharts.render"].Count));

        await _ctx.DisposeComponentsAsync();

        Assert.Equal(4, _ctx.JSInterop.Invocations["pitchiefCharts.destroy"].Count);
    }
}
