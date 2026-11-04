using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Track;
using Bunit.Rendering;
using PitChief.UI.Components;

namespace PitChief.Tests.UI;

/// <summary>The racing line map: two lines, markers, mini-sectors, zoom, cursor.</summary>
[Collection(UiCollection.Name)]
public sealed class RacingLineMapTests : IDisposable
{
    private const double Length = 3000;
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    /// <summary>A circle of 3000 m; <paramref name="offset"/> metres wider (B drives outside A).</summary>
    private static List<LapPoint> Lap(double offset = 0, Func<int, bool>? hole = null)
    {
        var r = Length / (2 * Math.PI) + offset;
        return [.. Enumerable.Range(0, RecordedLap.PointCount).Select(i =>
        {
            var d = i * Length / (RecordedLap.PointCount - 1);
            var a = d / Length * 2 * Math.PI;
            var gone = hole?.Invoke(i) == true;
            return new LapPoint((float)d, (float)(d / 50), 180, 1, 0, 3, 0,
                gone ? float.NaN : (float)(r * Math.Cos(a)), gone ? float.NaN : (float)(r * Math.Sin(a)));
        })];
    }

    private static readonly Corner Turn = new(1, 200, 180, 230);
    private static readonly IReadOnlyList<MiniSector> Sectors = [.. Enumerable.Range(0, MiniSectors.Count)
        .Select(k => new MiniSector(k, k * 150, (k + 1) * 150, 3, 3, k % 2 == 0 ? 0.05 : -0.05, 150, 150))];

    private IRenderedComponent<RacingLineMap> Render(List<LapPoint>? a = null, List<LapPoint>? b = null,
        Action<(double From, double To)?>? onRange = null)
    {
        a ??= Lap();
        b ??= Lap(5);
        return _ctx.RenderWithServices<RacingLineMap>(p => p
            .Add(x => x.A, a)
            .Add(x => x.B, b)
            .Add(x => x.Corners, [Turn])
            .Add(x => x.Markers, [(new CornerMarkers(185, 200, 215), new CornerMarkers(187, 201, 214))])
            .Add(x => x.MiniSectors, Sectors)
            .Add(x => x.OnRangeChanged, r => onRange?.Invoke(r)));
    }

    private static double ViewWidth(IRenderedComponent<RacingLineMap> cut)
        => double.Parse(cut.Find("svg.racing-line").GetAttribute("viewBox")!.Split(' ')[2], CultureInfo.InvariantCulture);

    [Fact]
    public void Draws_two_lines_markers_and_twenty_mini_sectors()
    {
        var cut = Render();

        Assert.Single(cut.FindAll(".line-a"));
        Assert.Single(cut.FindAll(".line-b"));
        Assert.Equal(MiniSectors.Count, cut.FindAll(".mini-sector").Count);
        Assert.Contains("gain", cut.Find(".mini-sector[data-index='1']").ClassList);
        Assert.Contains("loss", cut.Find(".mini-sector[data-index='0']").ClassList);
        foreach (var kind in new[] { "brake", "apex", "throttle" })
        {
            Assert.Single(cut.FindAll($".marker.{kind}.a"));
            Assert.Single(cut.FindAll($".marker.{kind}.b"));
        }
        Assert.Single(cut.FindAll(".corner-mark"));
    }

    private static (double X, double Y) Centre(IRenderedComponent<RacingLineMap> cut)
    {
        // The circle's centre on the map: the middle of the drawn box (A and B are concentric).
        var box = cut.Find("svg.racing-line").GetAttribute("viewBox")!.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
        return (box[0] + box[2] / 2, box[1] + box[3] / 2);
    }

    private static double Attr(AngleSharp.Dom.IElement e, string name) => double.Parse(e.GetAttribute(name)!, CultureInfo.InvariantCulture);

    [Fact]
    public void Legend_names_line_a_and_line_b()
    {
        var cut = _ctx.RenderWithServices<RacingLineMap>(p => p
            .Add(x => x.A, Lap()).Add(x => x.B, Lap(5))
            .Add(x => x.LabelA, "A · Lap 5").Add(x => x.LabelB, "B · Frison"));

        Assert.Equal("A · Lap 5", cut.Find(".map-key .key-a").TextContent.Trim());
        Assert.Equal("B · Frison", cut.Find(".map-key .key-b").TextContent.Trim());
    }

    [Fact]
    public void Legend_without_b_names_only_a()
    {
        var cut = _ctx.RenderWithServices<RacingLineMap>(p => p.Add(x => x.A, Lap()).Add(x => x.LabelA, "A · Lap 5"));

        Assert.Single(cut.FindAll(".map-key .key-a"));
        Assert.Empty(cut.FindAll(".map-key .key-b"));
    }

    [Fact]
    public void Corner_number_sits_outside_the_track_with_a_leader_line()
    {
        var cut = Render();
        var (cx, cy) = Centre(cut);
        var label = cut.Find(".corner-mark circle");
        var leader = cut.Find(".corner-mark .corner-leader");

        // The track is a circle turning one way: outside = farther from the centre than both lines.
        var projection = TrackProjection.Of(Lap().Concat(Lap(5)))!;
        var (ax, ay) = projection.Map(Lap(5)[Turn.ApexIndex].X, Lap(5)[Turn.ApexIndex].Z);
        var outerLine = Math.Sqrt((ax - cx) * (ax - cx) + (ay - cy) * (ay - cy));
        var (lx, ly) = (Attr(label, "cx"), Attr(label, "cy"));
        var labelR = Math.Sqrt((lx - cx) * (lx - cx) + (ly - cy) * (ly - cy));
        Assert.True(labelR - Attr(label, "r") > outerLine + 5, $"label at {labelR:0} (r {Attr(label, "r"):0}), outer line at {outerLine:0}");
        Assert.NotNull(leader.GetAttribute("x1"));
    }

    [Fact]
    public void Brake_point_is_a_bar_across_the_track()
    {
        var cut = Render();
        var (cx, cy) = Centre(cut);
        var bar = cut.Find("line.marker.brake.a");

        // Across a circle = along the radius: the bar's direction is parallel to centre → bar middle.
        var (x1, y1, x2, y2) = (Attr(bar, "x1"), Attr(bar, "y1"), Attr(bar, "x2"), Attr(bar, "y2"));
        var (mx, my) = ((x1 + x2) / 2 - cx, (y1 + y2) / 2 - cy);
        var (dx, dy) = (x2 - x1, y2 - y1);
        var cos = Math.Abs(mx * dx + my * dy) / Math.Sqrt((mx * mx + my * my) * (dx * dx + dy * dy));
        Assert.True(cos > 0.98, $"cos {cos:0.000}");
    }

    [Fact]
    public void Track_is_drawn_as_a_ribbon_under_the_lines()
    {
        var cut = Render();

        var svg = cut.Find("svg.racing-line").InnerHtml;
        Assert.True(svg.IndexOf("track-ribbon", StringComparison.Ordinal) < svg.IndexOf("line-a", StringComparison.Ordinal));
    }

    [Fact]
    public void Whole_track_view_is_marked_overview_until_zoomed()
    {
        // In the overview only the brake bars show (CSS); minimum and throttle marks appear once zoomed in.
        var cut = Render();
        Assert.Contains("overview", cut.Find("svg.racing-line").ClassList);

        cut.Find(".corner-mark").Click();

        Assert.DoesNotContain("overview", cut.Find("svg.racing-line").ClassList);
    }

    private static TrackGeometry Edges()
    {
        var inner = Lap(-6);
        var outer = Lap(8);
        return new TrackGeometry([.. Lap().Select(p => new TrackPoint(p.Distance, p.X, p.Z))],
            [.. outer.Select(p => new EdgePoint(p.X, p.Z))], [.. inner.Select(p => new EdgePoint(p.X, p.Z))], Length, TrackGeometrySource.GameFile);
    }

    [Fact]
    public void Map_draws_track_edges_instead_of_the_ribbon()
    {
        var cut = _ctx.RenderWithServices<RacingLineMap>(p => p.Add(x => x.A, Lap()).Add(x => x.B, Lap(5)).Add(x => x.Edges, Edges()));

        Assert.Equal(2, cut.FindAll(".track-edge").Count);
        Assert.Single(cut.FindAll(".track-surface"));
        Assert.Empty(cut.FindAll(".track-ribbon"));
    }

    [Fact]
    public void Edges_with_gaps_draw_no_surface_and_no_chord()
    {
        // Final review: each piece of a broken edge was closed on its own, filling wedges across the infield.
        var e = Edges();
        var holed = new TrackGeometry(e.Line, [.. e.Left.Select((p, i) => i is > 100 and < 110 ? new EdgePoint(float.NaN, float.NaN) : p)], e.Right,
            e.Length, TrackGeometrySource.Laps);

        var cut = _ctx.RenderWithServices<RacingLineMap>(p => p.Add(x => x.A, Lap()).Add(x => x.Edges, holed));

        Assert.Empty(cut.FindAll(".track-surface"));
        Assert.NotEmpty(cut.FindAll(".track-ribbon"));
        Assert.Equal(3, cut.FindAll(".track-edge").Count);   // left in two pieces, right whole
    }

    [Fact]
    public void Ideal_line_is_toggled_from_the_map()
    {
        // User 2026-11-04: the map's button shows the computed ideal line (the AI line option is gone).
        var ideal = Lap(2).Select(p => new TrackPoint(p.Distance, p.X, p.Z)).ToList();
        var cut = _ctx.RenderWithServices<RacingLineMap>(p => p.Add(x => x.A, Lap()).Add(x => x.IdealLine, ideal));
        Assert.Empty(cut.FindAll(".line-ideal"));

        cut.Find("#map-ideal-toggle").Click();

        Assert.Single(cut.FindAll(".line-ideal"));
        Assert.Contains("active", cut.Find("#map-ideal-toggle").ClassList);
        Assert.Empty(cut.FindAll("#map-ai-toggle"));
    }

    [Fact]
    public void Without_an_ideal_line_there_is_no_toggle()
        => Assert.Empty(Render().FindAll("#map-ideal-toggle"));

    [Fact]
    public void Edges_note_is_shown_when_more_laps_are_needed()
    {
        var cut = _ctx.RenderWithServices<RacingLineMap>(p => p.Add(x => x.A, Lap()).Add(x => x.EdgesNote, "more laps"));

        Assert.Equal("more laps", cut.Find("#map-edges-note").TextContent.Trim());
    }

    [Fact]
    public void Line_breaks_where_points_have_no_position()
    {
        var cut = Render(b: Lap(5, i => i is > 100 and < 120));

        Assert.Equal(2, cut.FindAll(".line-b").Count);
    }

    [Fact]
    public void Clicking_a_corner_zooms_to_150_m_around_it()
    {
        (double From, double To)? range = null;
        var cut = Render(onRange: r => range = r);
        var full = ViewWidth(cut);

        cut.Find(".corner-mark").Click();

        var apex = Lap()[Turn.ApexIndex].Distance;
        Assert.Equal(apex - 150, range!.Value.From, 1);
        Assert.Equal(apex + 150, range.Value.To, 1);
        Assert.True(ViewWidth(cut) < full / 2);
    }

    [Fact]
    public void Clicking_a_mini_sector_zooms_around_its_middle()
    {
        (double From, double To)? range = null;
        var cut = Render(onRange: r => range = r);

        cut.Find(".mini-sector[data-index='4']").Click();

        Assert.Equal(675 - 150, range!.Value.From, 1);
        Assert.Equal(675 + 150, range.Value.To, 1);
    }

    [Fact]
    public void Reset_shows_the_whole_track_again()
    {
        (double From, double To)? range = (0, 1);
        var cut = Render(onRange: r => range = r);
        var full = ViewWidth(cut);
        cut.Find(".corner-mark").Click();

        cut.Find(".map-reset").Click();

        Assert.Null(range);
        Assert.Equal(full, ViewWidth(cut), 1);
    }

    /// <summary>The same circle, driven faster: <paramref name="speed"/> m/s instead of 50.</summary>
    private static List<LapPoint> Faster(double speed) => [.. Lap(5).Select(p => p with { Time = (float)(p.Distance / speed) })];

    private static (double X, double Y) Dot(IRenderedComponent<RacingLineMap> cut, string css)
    {
        var dot = cut.Find(css);
        return (double.Parse(dot.GetAttribute("cx")!, CultureInfo.InvariantCulture), double.Parse(dot.GetAttribute("cy")!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Time_cursor_puts_each_lap_where_it_was_at_that_moment()
    {
        // A at 50 m/s, B at 60 m/s: after 20 s A is at 1000 m, B at 1200 m (the ghost ahead).
        var a = Lap();
        var b = Faster(60);
        var cut = Render(a, b);

        cut.Render(p => p.Add(x => x.CursorTime, 20.0));

        var projection = TrackProjection.Of(a.Concat(b))!;
        var atA = LapPosition.AtTime(a, 20)!.Value;
        var atB = LapPosition.AtTime(b, 20)!.Value;
        Assert.Equal(1000, atA.Distance, 0);
        Assert.Equal(1200, atB.Distance, 0);
        var (ax, ay) = Dot(cut, ".cursor-a");
        var (bx, by) = Dot(cut, ".cursor-b");
        var (ex, ey) = projection.Map(atA.X, atA.Z);
        var (fx, fy) = projection.Map(atB.X, atB.Z);
        Assert.Equal(ex, ax, 0.5);
        Assert.Equal(ey, ay, 0.5);
        Assert.Equal(fx, bx, 0.5);
        Assert.Equal(fy, by, 0.5);
    }

    [Fact]
    public void Hovering_the_map_does_not_move_the_position()
    {
        var a = Lap();
        var projection = TrackProjection.Of(a.Concat(Lap(5)))!;
        var (x, y) = projection.Map(a[100].X, a[100].Z);
        _ctx.JSInterop.Setup<double[]>("pitchiefMap.toSvg", _ => true).SetResult([x, y]);
        var cut = Render(a);

        cut.Find("svg.racing-line").MouseMove(new MouseEventArgs { ClientX = 10, ClientY = 10 });

        Assert.Empty(cut.FindAll(".cursor-a"));
    }

    [Fact]
    public void Key_buttons_hide_and_show_a_lap()
    {
        var cut = Render();

        cut.Find("#map-show-b").Click();

        Assert.Empty(cut.FindAll(".line-b"));
        Assert.Empty(cut.FindAll(".marker.b"));
        Assert.Single(cut.FindAll(".line-a"));
        Assert.Contains("off", cut.Find("#map-show-b").ClassList);

        cut.Find("#map-show-b").Click();
        cut.Find("#map-show-a").Click();

        Assert.Single(cut.FindAll(".line-b"));
        Assert.Empty(cut.FindAll(".line-a"));
        Assert.Empty(cut.FindAll(".marker.a"));
    }

    private static double[] Box(IRenderedComponent<RacingLineMap> cut)
        => cut.Find("svg.racing-line").GetAttribute("viewBox")!.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    [Fact]
    public void Playing_in_a_zoomed_view_keeps_the_dot_in_the_middle()
    {
        var cut = Render();
        cut.Find(".corner-mark").Click();   // zoom around point 200 (≈ 1202 m)

        cut.Render(p => p.Add(x => x.CursorTime, 50.0).Add(x => x.Follow, true));   // A at 2500 m, far outside that view

        var box = Box(cut);
        var (dx, dy) = Dot(cut, ".cursor-a");
        Assert.Equal(box[0] + box[2] / 2, dx, 0.2);
        Assert.Equal(box[1] + box[3] / 2, dy, 0.2);
    }

    [Fact]
    public void Playing_from_the_whole_track_zooms_in_and_follows_the_dot()
    {
        // User 2026-11-04: playback follows the driver's dot smoothly, like a camera.
        var cut = Render();
        var full = ViewWidth(cut);

        cut.Render(p => p.Add(x => x.CursorTime, 20.0).Add(x => x.Follow, true));
        var box = Box(cut);
        var (x1, y1) = Dot(cut, ".cursor-a");
        Assert.True(box[2] < full / 2);
        Assert.Equal(box[0] + box[2] / 2, x1, 0.2);
        Assert.Equal(box[1] + box[3] / 2, y1, 0.2);

        cut.Render(p => p.Add(x => x.CursorTime, 20.5));
        box = Box(cut);
        var (x2, y2) = Dot(cut, ".cursor-a");
        Assert.Equal(box[0] + box[2] / 2, x2, 0.2);   // every step re-centred, not only when the dot leaves the view
        Assert.Equal(box[1] + box[3] / 2, y2, 0.2);
    }

    [Fact]
    public void New_laps_clear_zoom_and_cursor()
    {
        var cut = Render();
        var full = ViewWidth(cut);
        cut.Find(".corner-mark").Click();

        cut.Render(p => p.Add(x => x.B, Lap(8)));

        Assert.Equal(full, ViewWidth(cut), 0);
    }

    [Fact]
    public void Range_from_outside_zooms_the_map()
    {
        var cut = Render();
        var full = ViewWidth(cut);

        cut.Render(p => p.Add(x => x.Range, (1000.0, 1300.0)));

        Assert.True(ViewWidth(cut) < full / 2);
    }

    [Fact]
    public void Without_positions_shows_a_message_instead_of_the_map()
    {
        var noPositions = Lap(hole: _ => true);
        var cut = Render(noPositions, noPositions);

        Assert.Empty(cut.FindAll("svg.racing-line"));
        Assert.NotNull(cut.Find("#racing-line-missing"));
    }

    [Fact]
    public void Moving_the_cursor_does_not_lay_the_map_out_again()
    {
        // Review: every parent render (≈ 20/s while the cursor moves) rebuilt both 500-point lines and the mini-sectors.
        var cut = Render();
        var builds = cut.Instance.LayoutBuilds;

        for (var t = 2.0; t < 12; t += 1) cut.Render(p => p.Add(x => x.CursorTime, t));

        Assert.Equal(builds, cut.Instance.LayoutBuilds);
    }

    [Fact]
    public void A_click_released_before_the_pointer_position_arrives_does_not_pan()
    {
        // Review: pointerup during the await in pointerdown left the map panning with no button held.
        var cut = Render();
        cut.Find(".corner-mark").Click();
        var zoomed = cut.Find("svg.racing-line").GetAttribute("viewBox");
        var pending = _ctx.JSInterop.Setup<double[]>("pitchiefMap.toSvg", _ => true);

        cut.Find("svg.racing-line").PointerDown(new PointerEventArgs { ClientX = 10, ClientY = 10 });
        cut.Find("svg.racing-line").PointerUp(new PointerEventArgs { ClientX = 10, ClientY = 10 });
        pending.SetResult([100, 100]);
        var moving = _ctx.JSInterop.Setup<double[]>("pitchiefMap.toSvg", _ => true);
        moving.SetResult([400, 400]);
        cut.Find("svg.racing-line").MouseMove(new MouseEventArgs { ClientX = 300, ClientY = 300 });

        Assert.Equal(zoomed, cut.Find("svg.racing-line").GetAttribute("viewBox"));
    }
}
