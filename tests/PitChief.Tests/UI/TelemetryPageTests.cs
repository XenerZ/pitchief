using Bunit;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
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

    /// <summary>A lap on the same circle whose time grows by the given loss across each corner window (distinct losses per corner).</summary>
    private static IReadOnlyList<LapPoint> Ramped(params (int Entry, int Exit, float Loss)[] windows)
        => [.. Points().Select((p, i) => p with
        {
            Time = p.Time + windows.Sum(w => w.Loss * Math.Clamp((i - w.Entry) / (float)(w.Exit - w.Entry), 0f, 1f)),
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

    private IRenderedComponent<TelemetryPage> RenderPage(TimeSpan? refreshEvery = null)
    {
        _ctx.Activate();
        return refreshEvery is { } interval
            ? _ctx.RenderWithServices<TelemetryPage>(p => p.Add(c => c.RefreshInterval, interval))
            : _ctx.RenderWithServices<TelemetryPage>();
    }

    private static string BLap(IRenderedComponent<TelemetryPage> cut) => cut.Find("#compare-b-lap").GetAttribute("data-lap-id") ?? "";

    /// <summary>A faster lap saved in session 1 (the store changes; the service raises a new summary).</summary>
    private void SaveLap(long id, int number, double time)
    {
        var s = _ctx.TelemetryStore;
        s.Laps[id] = Lap(id, 1, number, time);
        s.Points[id] = Points(0.0005f);
        s.Sessions[0] = Session(1, "Le Mans", At.AddHours(1), number, time);
        _ctx.Telemetry.LastSummary = new LapSummary(s.Laps[id], number, time, null, [], []);
        _ctx.Telemetry.Raise();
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

        static int SeriesCount(object data) => ((Array)data.GetType().GetProperty("series")!.GetValue(data)!).Length;
        var counts = calls.ToDictionary(c => ((string)c.Arguments[0]!).Split('-')[^1], c => SeriesCount(c.Arguments[1]!));
        Assert.Equal(1, counts["delta"]);
        Assert.Equal(2, counts["speed"]);
        Assert.Equal(2, counts["throttle"]);
        Assert.Equal(2, counts["brake"]);
    }

    [Fact]
    public void Reset_button_resets_the_chart_zoom()
    {
        Seed();
        var cut = CompareLaps();
        cut.WaitForAssertion(() => Assert.Equal(4, _ctx.JSInterop.Invocations["pitchiefCharts.render"].Count));

        var button = cut.Find("#lap-charts .charts-reset");
        Assert.Equal("RESET", button.TextContent.Trim());
        button.Click();

        cut.WaitForAssertion(() => Assert.Single(_ctx.JSInterop.Invocations["pitchiefCharts.reset"]));
        Assert.EndsWith("-delta", (string)_ctx.JSInterop.Invocations["pitchiefCharts.reset"][0].Arguments[0]!);
    }

    [Fact]
    public void Corner_table_sorted_by_loss_and_click_moves_cursor()
    {
        Seed();
        _ctx.TelemetryStore.Points[11] = Ramped((80, 120, 0.05f), (280, 320, 0.30f), (430, 470, 0.15f));
        var cut = CompareLaps();

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("#corner-table .corner-row").Count));
        var rows = cut.FindAll("#corner-table .corner-row");
        var numbers = rows.Select(r => r.GetAttribute("data-corner") ?? "").ToArray();
        Assert.Equal(["2", "3", "1"], numbers);
        var losses = rows.Select(r => double.Parse(
            r.QuerySelectorAll("td")[1].TextContent.Trim().TrimStart('+').Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(losses.OrderByDescending(l => l), losses);
        Assert.Equal([0.30, 0.15, 0.05], losses.Select(l => Math.Round(l, 2)));

        var before = CursorCalls();
        cut.FindAll("#corner-table .corner-row")[0].Click();
        cut.WaitForAssertion(() => Assert.True(CursorCalls() > before));
        var apexOfFirst = Corners.Single(c => c.Number.ToString() == numbers[0]).ApexIndex;
        Assert.All(_ctx.JSInterop.Invocations["pitchiefCharts.setCursor"],
            c => Assert.Equal(apexOfFirst * 10.0, Convert.ToDouble(c.Arguments[1])));
    }

    [Fact]
    public void Corner_comments_sit_in_their_own_full_width_row()
    {
        // Smoke test (AC): in the narrow card the comments column was pushed outside the table.
        Seed();
        _ctx.TelemetryStore.Points[11] = Ramped((80, 120, 0.05f), (280, 320, 0.30f), (430, 470, 0.15f));
        var cut = CompareLaps();

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("#corner-table .corner-row").Count));
        Assert.Equal(5, cut.FindAll("#corner-table thead th").Count);
        Assert.All(cut.FindAll("#corner-table .corner-row"), r => Assert.Equal(5, r.QuerySelectorAll("td").Length));
        var comments = cut.FindAll("#corner-table .corner-comments td");
        Assert.Equal(3, comments.Count);
        Assert.All(comments, c => Assert.Equal("5", c.GetAttribute("colspan")));
    }

    [Fact]
    public void Racing_line_map_shows_mini_sectors_and_a_corner_row_click_moves_the_cursor()
    {
        // S3a: the loss-coloured outline became the racing line map (a corner on the map zooms; a table row moves the cursor).
        Seed();
        var cut = CompareLaps();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#racing-line-card .mini-sector")));
        var before = CursorCalls();
        cut.InvokeAsync(() => cut.Find("#corner-table .corner-row").Click());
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

    [Theory]
    [InlineData(TelemetryStoreProblem.Recovered, "odłożono ją na bok")]
    [InlineData(TelemetryStoreProblem.WriteFailed, "Nie udało się zapisać")]
    [InlineData(TelemetryStoreProblem.Unavailable, "jest niedostępna")]
    public void Store_problem_shows_a_localized_message_without_the_raw_text(TelemetryStoreProblem problem, string expected)
    {
        Seed();
        _ctx.TelemetryStore.Problem = problem;
        _ctx.TelemetryStore.LastError = @"SQLite Error 13: 'database or disk is full' C:\Users\x\sessions.db";
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Contains(expected, cut.Find("#telemetry-error").TextContent));
        Assert.DoesNotContain("SQLite", cut.Markup);
        Assert.DoesNotContain("sessions.db", cut.Markup);
    }

    [Fact]
    public void Store_problem_is_shown_in_english_too()
    {
        Seed();
        _ctx.TelemetryStore.Problem = TelemetryStoreProblem.Unavailable;
        _ctx.State.SetCulture(PitChief.UI.AppState.English);
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Contains("database is unavailable", cut.Find("#telemetry-error").TextContent));
    }

    [Fact]
    public void Store_error_appearing_later_is_shown_by_the_timer_refresh()
    {
        Seed();
        var cut = RenderPage(TimeSpan.FromMilliseconds(50));
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".session-item").Count));
        Assert.Empty(cut.FindAll("#telemetry-error"));

        _ctx.TelemetryStore.Problem = TelemetryStoreProblem.WriteFailed;

        cut.WaitForAssertion(() => Assert.Contains("Nie udało się zapisać", cut.Find("#telemetry-error").TextContent));
    }

    [Fact]
    public void Timer_refresh_lists_sessions_saved_without_a_new_summary()
    {
        Seed();
        var cut = RenderPage(TimeSpan.FromMilliseconds(50));
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".session-item").Count));

        // E.g. an out-lap below the qualifying coverage opens a session; LastSummary stays as it was.
        _ctx.TelemetryStore.Sessions.Add(Session(4, "Spa", At.AddHours(1), 1, 140.0));

        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll(".session-item").Count));
    }

    [Fact]
    public void Session_best_B_retargets_when_a_faster_lap_is_saved()
    {
        Seed();
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 10);
        cut.WaitForAssertion(() => Assert.Equal("11", BLap(cut)));

        SaveLap(13, 4, 80.0);

        cut.WaitForAssertion(() => Assert.Equal("13", BLap(cut)));
        Assert.True(cut.Find("#ref-b option[value='session-best']").HasAttribute("selected"));
    }

    [Fact]
    public void B_falls_back_to_the_default_when_A_becomes_the_session_best()
    {
        Seed();
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 10);
        cut.WaitForAssertion(() => Assert.Equal("11", BLap(cut)));

        // Lap 10 is re-evaluated as valid and fastest: the session-best option (A itself) disappears.
        var s = _ctx.TelemetryStore;
        s.Laps[10] = Lap(10, 1, 1, 70.0);
        s.Sessions[0] = Session(1, "Le Mans", At.AddHours(1), 3, 70.0);
        _ctx.Telemetry.LastSummary = new LapSummary(s.Laps[10], 1, 70.0, null, [], []);
        _ctx.Telemetry.Raise();

        cut.WaitForAssertion(() => Assert.Equal("20", BLap(cut)));
        Assert.True(cut.Find("#ref-b option[value='record']").HasAttribute("selected"));
        Assert.Empty(cut.FindAll("#ref-b option[value='session-best']"));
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

    // ---------------------------------------------------------------- live reference from history (ruling R13)

    /// <summary>The game currently drives Le Mans with the Porsche (the track/car of sessions 1 and 2).</summary>
    private void DriveLeMans()
        => _ctx.RaceStream.Current = RaceState.Empty with
        {
            Session = new SessionKey("Me", 5000, "LMU", "Le Mans", "Porsche 963", "Practice"),
            InSession = true,
        };

    [Fact]
    public void Lap_A_can_be_made_the_live_reference()
    {
        Seed();
        DriveLeMans();
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 11);

        cut.WaitForElement("#live-ref-a").Click();

        cut.WaitForAssertion(() => Assert.Contains("odniesieniem na żywo", cut.Find("#live-ref-message").TextContent));
        lock (_ctx.Telemetry.Calls) Assert.Equal([new ReferenceChoice(ReferenceKind.Lap, 11)], _ctx.Telemetry.Calls);
        Assert.False(cut.Find("#live-ref-message").ClassList.Contains("error"));
    }

    [Fact]
    public void Concrete_lap_B_can_be_made_the_live_reference()
    {
        Seed();
        DriveLeMans();
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 11);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#ref-b option")));
        Assert.Empty(cut.FindAll("#live-ref-b")); // B is the session best (not a concrete lap choice)

        cut.Find("#ref-b").Change("lap:21");
        cut.WaitForElement("#live-ref-b").Click();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#live-ref-message")));
        lock (_ctx.Telemetry.Calls) Assert.Equal([new ReferenceChoice(ReferenceKind.Lap, 21)], _ctx.Telemetry.Calls);
    }

    [Fact]
    public void Failed_live_reference_change_shows_a_localized_error()
    {
        Seed();
        DriveLeMans();
        _ctx.Telemetry.FailSetReference = new InvalidOperationException("queue closed");
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 11);

        cut.WaitForElement("#live-ref-a").Click();

        cut.WaitForAssertion(() => Assert.Contains("Nie udało się ustawić odniesienia", cut.Find("#live-ref-message").TextContent));
        Assert.True(cut.Find("#live-ref-message").ClassList.Contains("error"));
        Assert.DoesNotContain("queue closed", cut.Markup);
    }

    [Fact]
    public void Live_reference_action_is_disabled_for_another_track_or_without_a_live_session()
    {
        Seed();
        var cut = RenderPage();
        SelectSession(cut, 1);
        SelectLapA(cut, 11);
        Assert.True(cut.WaitForElement("#live-ref-a").HasAttribute("disabled"));

        _ctx.RaceStream.Current = RaceState.Empty with
        {
            Session = new SessionKey("Me", 5000, "LMU", "Monza", "Porsche 963", "Practice"),
            InSession = true,
        };
        cut.Render();
        Assert.True(cut.Find("#live-ref-a").HasAttribute("disabled"));
        cut.Find("#live-ref-a").Click();
        lock (_ctx.Telemetry.Calls) Assert.Empty(_ctx.Telemetry.Calls);
    }

    [Fact]
    public void Partial_lap_is_flagged_and_never_offered_as_B()
    {
        Seed();
        _ctx.TelemetryStore.Laps[13] = new StoredLap(13, 1, 4, 70.0, false, false, 0.97, At, Partial: true);
        _ctx.TelemetryStore.Points[13] = Points();
        var cut = RenderPage();
        SelectSession(cut, 1);

        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll(".lap-row").Count));
        var row = cut.Find("[data-lap-id='13']").InnerHtml;
        Assert.Contains("lap-partial", row);
        Assert.DoesNotContain("lap-pit", row);
        Assert.DoesNotContain("lap-best", row);

        SelectLapA(cut, 10);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#ref-b option")));
        Assert.DoesNotContain("lap:13", cut.FindAll("#ref-b option").Select(o => o.GetAttribute("value")));
    }

    // ---------------------------------------------------------------- growth caps (ruling R14)

    [Fact]
    public void Session_list_shows_the_50_most_recent_sessions_with_a_note()
    {
        for (var i = 1; i <= 55; i++) _ctx.TelemetryStore.Sessions.Add(Session(i, "Le Mans", At.AddHours(i)));
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Equal(50, cut.FindAll(".session-item").Count));
        var ids = cut.FindAll(".session-item").Select(e => e.GetAttribute("data-session-id")).ToArray();
        Assert.Equal("55", ids[0]);
        Assert.Equal("6", ids[^1]);
        Assert.Contains("50", cut.Find("#sessions-capped").TextContent);
    }

    [Fact]
    public void Few_sessions_show_no_cap_note()
    {
        Seed();
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".session-item").Count));
        Assert.Empty(cut.FindAll("#sessions-capped"));
    }

    [Fact]
    public void B_offers_laps_of_the_10_most_recent_other_sessions_only()
    {
        var s = _ctx.TelemetryStore;
        s.Sessions.Add(Session(100, "Le Mans", At.AddDays(1)));
        s.Laps[1000] = Lap(1000, 100, 1, 84.0);
        s.Points[1000] = Points();
        for (var i = 1; i <= 12; i++)
        {
            s.Sessions.Add(Session(i, "Le Mans", At.AddHours(i)));
            for (var n = 1; n <= 22; n++)
            {
                var id = i * 100 + n;
                s.Laps[id] = Lap(id, i, n, 80 + n);
            }
        }

        var cut = RenderPage();
        SelectSession(cut, 100);
        SelectLapA(cut, 1000);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#ref-b option")));
        var values = cut.FindAll("#ref-b option").Select(o => o.GetAttribute("value") ?? "").Where(v => v.StartsWith("lap:")).ToArray();

        // Sessions 3..12 are the 10 most recent others; 1 and 2 are not looked at. Each gives its 20 fastest laps.
        Assert.Equal(10 * 20, values.Length);
        Assert.DoesNotContain(values, v => v is "lap:101" or "lap:201");
        Assert.Contains("lap:301", values);
        Assert.Contains("lap:1220", values);
        Assert.DoesNotContain("lap:1221", values);
    }
}
