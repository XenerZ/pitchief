using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

/// <summary>The "Na żywo" page: delta bar, race cards, fuel and pit window, last lap analysis and the track map.</summary>
[Collection(UiCollection.Name)]
public sealed class LivePageTests : IDisposable
{
    private static readonly SessionKey Key = new("pitchief", 1000, "LMU", "Le Mans", "Porsche 963", "Practice");
    private static readonly ReferenceChoice SessionBest = new(ReferenceKind.SessionBest, null);
    private static readonly DateTimeOffset At = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static RaceState Racing(TelemetryFrame frame, FuelEstimate? fuel = null)
        => new(Key, frame, fuel ?? FuelEstimate.None, At, null, InSession: true);

    private static TelemetryFrame Frame(int lap = 5) => new()
    {
        Position = 3,
        CurrentLap = lap,
        SessionNumberOfLaps = 20,
        CompletedLaps = lap - 1,
        LapTimePrevious = 83.456,
        LapTimeBest = 82.1,
        GapAhead = 1.234,
        GapBehind = 0.5,
        Flag = 1,
        WorldPosition_x = 100,
        WorldPosition_z = 0,
    };

    private static StoredLap Lap(long id, int number, double time, bool valid = true)
        => new(id, 7, number, time, valid, false, 1.0, At);

    private static IReadOnlyList<LapPoint> Circle(float radius = 100)
        => [.. Enumerable.Range(0, 500).Select(i =>
        {
            var a = i / 500.0 * 2 * Math.PI;
            return new LapPoint(i * 10, i * 0.17f, 150, 1, 0, 4, 0, (float)(radius * Math.Cos(a)), (float)(radius * Math.Sin(a)));
        })];

    private static CornerComparison Loss(int number, int apex, double loss, params CornerComment[] comments)
        => new(new Corner(number, apex, apex - 20, apex + 20), loss, null, null, 0, comments);

    private IRenderedComponent<Live> RenderLive(RaceState? state = null)
    {
        _ctx.Activate();
        if (state is not null) _ctx.RaceStream.Current = state;
        return _ctx.RenderWithServices<Live>();
    }

    [Fact]
    public void Shows_waiting_when_no_telemetry()
    {
        var cut = RenderLive();

        Assert.Contains("Czekam na telemetrię z gry…", cut.Find("#live-waiting").TextContent);
        Assert.Empty(cut.FindAll("#live-position"));
        Assert.Empty(cut.FindAll("#fuel-card"));
    }

    [Fact]
    public void Delta_bar_is_green_when_gaining_red_when_losing()
    {
        _ctx.Activate();
        var gain = _ctx.RenderWithServices<PitChief.UI.Components.DeltaBar>(p => p
            .Add(c => c.Delta, new LiveDelta(-0.214, 82.886, SessionBest)));

        Assert.Contains("gain", gain.Find("#delta").ClassList);
        Assert.DoesNotContain("loss", gain.Find("#delta").ClassList);
        Assert.Equal("−0,214", gain.Find("#delta-value").TextContent.Trim());
        Assert.Contains("1:22.886", gain.Find("#delta-predicted").TextContent);

        var loss = _ctx.Render<PitChief.UI.Components.DeltaBar>(p => p
            .Add(c => c.Delta, new LiveDelta(0.120, 83.22, SessionBest)));

        Assert.Contains("loss", loss.Find("#delta").ClassList);
        Assert.Equal("+0,120", loss.Find("#delta-value").TextContent.Trim());
    }

    [Fact]
    public void Delta_uses_a_decimal_point_in_english()
    {
        _ctx.Activate();
        _ctx.State.SetCulture(PitChief.UI.AppState.English);
        var cut = _ctx.RenderWithServices<PitChief.UI.Components.DeltaBar>(p => p
            .Add(c => c.Delta, new LiveDelta(-0.214, 82.886, SessionBest)));

        Assert.Equal("−0.214", cut.Find("#delta-value").TextContent.Trim());
    }

    [Fact]
    public void Delta_shows_dash_without_reference()
    {
        _ctx.Telemetry.Delta = new LiveDelta(null, null, SessionBest);
        var cut = RenderLive(Racing(Frame()));

        var delta = cut.Find("#delta");
        Assert.Equal("—", cut.Find("#delta-value").TextContent.Trim());
        Assert.DoesNotContain("gain", delta.ClassList);
        Assert.DoesNotContain("loss", delta.ClassList);
        Assert.Contains("—", cut.Find("#delta-predicted").TextContent);
    }

    [Fact]
    public void Cards_show_position_lap_times_gaps_and_flag()
    {
        var cut = RenderLive(Racing(Frame()));

        Assert.Equal("P3", cut.Find("#live-position").TextContent.Trim());
        Assert.Equal("5 / 20", cut.Find("#live-lap").TextContent.Trim());
        Assert.Equal("1:23.456", cut.Find("#live-last").TextContent.Trim());
        Assert.Equal("1:22.100", cut.Find("#live-best").TextContent.Trim());
        Assert.Equal("1,234 s", cut.Find("#live-gap-ahead").TextContent.Trim());
        Assert.Equal("0,500 s", cut.Find("#live-gap-behind").TextContent.Trim());
        Assert.Contains("żółta", cut.Find("#live-flag").TextContent);
        Assert.Contains("flag-yellow", cut.Find("#live-flag").ClassList);
    }

    [Fact]
    public void Lap_card_shows_time_remaining_in_a_timed_session()
    {
        var cut = RenderLive(Racing(Frame() with { SessionNumberOfLaps = null, SessionTimeRemaining = 3725 }));

        Assert.Contains("1:02:05", cut.Find("#live-lap").TextContent);
    }

    [Fact]
    public void Last_lap_is_green_when_improved_best_is_violet()
    {
        var cut = RenderLive(Racing(Frame() with { LapTimePrevious = 82.1, LapTimeBest = 82.1 }));

        Assert.Contains("improved", cut.Find("#live-last").ClassList);
        Assert.Contains("best", cut.Find("#live-best").ClassList);

        _ctx.RaceStream.Publish(Racing(Frame()));
        cut.WaitForAssertion(() => Assert.DoesNotContain("improved", cut.Find("#live-last").ClassList));
        Assert.Contains("best", cut.Find("#live-best").ClassList);
    }

    [Fact]
    public void Fuel_card_shows_laps_left_to_finish_and_pit_window()
    {
        var cut = RenderLive(Racing(Frame(lap: 10), new FuelEstimate(20, 2.5, 8, 15, 3)));

        Assert.Equal("20,0 l", cut.Find("#fuel-left").TextContent.Trim());
        Assert.Equal("2,50 l", cut.Find("#fuel-avg").TextContent.Trim());
        Assert.Equal("8,0", cut.Find("#fuel-laps").TextContent.Trim());
        Assert.Equal("15,0 l", cut.Find("#fuel-to-finish").TextContent.Trim());
        Assert.Equal("najpóźniej na okrążeniu 17", cut.Find("#pit-window").TextContent.Trim());
    }

    [Fact]
    public void Pit_window_hidden_without_average_consumption()
    {
        var cut = RenderLive(Racing(Frame(lap: 10), new FuelEstimate(20, null, null, null, 0)));

        Assert.Equal("20,0 l", cut.Find("#fuel-left").TextContent.Trim());
        Assert.Empty(cut.FindAll("#pit-window"));
    }

    [Fact]
    public void Fuel_card_hidden_without_fuel_data()
    {
        var cut = RenderLive(Racing(Frame(), FuelEstimate.None));

        Assert.NotEmpty(cut.FindAll("#live-position"));
        Assert.Empty(cut.FindAll("#fuel-card"));
    }

    [Fact]
    public void Last_lap_card_lists_top_3_losses_with_comments()
    {
        _ctx.Telemetry.LastSummary = new LapSummary(
            Lap(11, 7, 84.0), 7, 84.0, 0.35,
            [
                Loss(4, 120, 0.15, new CornerComment(CornerCommentKind.BrakesEarlier, 12)),
                Loss(9, 300, 0.10, new CornerComment(CornerCommentKind.SlowerAtApex, 5), new CornerComment(CornerCommentKind.LaterOnThrottle, 9)),
                Loss(2, 60, 0.06, new CornerComment(CornerCommentKind.LosesOnExit, 0)),
            ],
            []);
        var cut = RenderLive(Racing(Frame()));

        Assert.Contains("1:24.000", cut.Find("#last-lap-time").TextContent);
        Assert.Equal("+0,350 s", cut.Find("#last-lap-diff").TextContent.Trim());
        var rows = cut.FindAll("#last-lap .loss-row");
        Assert.Equal(3, rows.Count);
        Assert.Contains("Zakręt 4", rows[0].TextContent);
        Assert.Contains("+0,150 s", rows[0].TextContent);
        Assert.Contains("hamujesz ok. 12 m wcześniej", rows[0].TextContent);
        Assert.Contains("w szczycie wolniej o 5 km/h", rows[1].TextContent);
        Assert.Contains("gaz ok. 9 m później", rows[1].TextContent);
        Assert.Contains("tracisz na wyjściu", rows[2].TextContent);
    }

    [Fact]
    public void Changing_reference_calls_service()
    {
        _ctx.TelemetryStore.Laps[11] = Lap(11, 3, 84.0);
        _ctx.TelemetryStore.Laps[12] = Lap(12, 4, 83.5, valid: false);
        _ctx.Telemetry.LastSummary = new LapSummary(Lap(12, 4, 83.5, valid: false), 4, 83.5, null, [], []);
        var cut = RenderLive(Racing(Frame()));

        cut.WaitForAssertion(() => Assert.Equal(4, cut.FindAll("#reference option").Count));
        Assert.Contains("nieważne", cut.Find("#reference option[value='lap:12']").TextContent);

        cut.Find("#reference").Change("record");
        cut.WaitForAssertion(() => Assert.Equal([new ReferenceChoice(ReferenceKind.Record, null)], _ctx.Telemetry.Calls));

        cut.Find("#reference").Change("lap:11");
        cut.WaitForAssertion(() => Assert.Equal(new ReferenceChoice(ReferenceKind.Lap, 11), _ctx.Telemetry.Calls[^1]));
        cut.WaitForAssertion(() => Assert.True(cut.Find("#reference option[value='lap:11']").HasAttribute("selected")));
    }

    [Fact]
    public void Invalid_reference_lap_is_marked()
    {
        _ctx.TelemetryStore.Record = Lap(21, 2, 81.0, valid: false);
        _ctx.TelemetryStore.Points[21] = Circle();
        _ctx.Telemetry.Reference = new ReferenceChoice(ReferenceKind.Record, null);
        var cut = RenderLive(Racing(Frame()));

        cut.WaitForAssertion(() => Assert.Contains("nieważne", cut.Find("#reference-invalid").TextContent));
    }

    [Fact]
    public void Track_map_draws_reference_outline_car_and_loss_corners()
    {
        _ctx.TelemetryStore.Record = Lap(21, 2, 81.0);
        _ctx.TelemetryStore.Points[21] = Circle();
        _ctx.Telemetry.Reference = new ReferenceChoice(ReferenceKind.Record, null);
        _ctx.Telemetry.LastSummary = new LapSummary(Lap(11, 7, 84.0), 7, 84.0, 0.35,
            [Loss(4, 120, 0.15), Loss(9, 300, 0.10)], []);
        var cut = RenderLive(Racing(Frame()));

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#track-map polyline.outline")));
        Assert.Single(cut.FindAll("#track-map circle.car"));
        Assert.Equal(2, cut.FindAll("#track-map .corner-mark").Count);
    }

    [Fact]
    public void Track_map_hidden_without_positions()
    {
        _ctx.Activate();
        var nan = Enumerable.Range(0, 500).Select(i => new LapPoint(i, i, 0, 0, 0, 0, 0, float.NaN, float.NaN)).ToList();
        var cut = _ctx.RenderWithServices<PitChief.UI.Components.TrackMap>(p => p
            .Add(c => c.Outline, nan)
            .Add(c => c.CarX, null)
            .Add(c => c.CarZ, null));

        Assert.Empty(cut.FindAll("svg"));
    }

    [Fact]
    public async Task Page_follows_the_stream_and_unsubscribes_on_dispose()
    {
        var cut = RenderLive(Racing(Frame()));
        Assert.Equal([10.0], _ctx.RaceStream.SubscribedHz);
        Assert.Equal(1, _ctx.Telemetry.SubscriberCount);

        await Task.Run(() => _ctx.RaceStream.Publish(Racing(Frame() with { Position = 1 })));
        cut.WaitForAssertion(() => Assert.Equal("P1", cut.Find("#live-position").TextContent.Trim()));

        _ctx.Telemetry.Delta = new LiveDelta(0.5, 84.0, SessionBest);
        await Task.Run(_ctx.Telemetry.Raise);
        cut.WaitForAssertion(() => Assert.Equal("+0,500", cut.Find("#delta-value").TextContent.Trim()));

        await _ctx.DisposeComponentsAsync();
        Assert.Equal(0, _ctx.RaceStream.SubscriberCount);
        Assert.Equal(0, _ctx.Telemetry.SubscriberCount);
    }

    [Fact]
    public void Nav_link_live_is_active()
    {
        _ctx.Activate();
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("live");
        var cut = _ctx.RenderWithServices<NavMenu>();

        var live = cut.Find("a.nav-link[href='live']");
        Assert.Contains("active", live.ClassList);
        Assert.Contains("Na żywo", live.TextContent);
    }
}
