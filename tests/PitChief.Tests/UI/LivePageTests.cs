using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;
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

    /// <summary>What the page shows, in one flat record: split into the player's sample and the session by <see cref="Racing"/>.</summary>
    private sealed record LiveFrame
    {
        public int? Position { get; init; }
        public int? CurrentLap { get; init; }
        public int? SessionNumberOfLaps { get; init; }
        public double? SessionTimeRemaining { get; init; }
        public int? CompletedLaps { get; init; }
        public double? LapTimePrevious { get; init; }
        public double? LapTimeBest { get; init; }
        public double? GapAhead { get; init; }
        public double? GapBehind { get; init; }
        public RaceFlag Flag { get; init; }
        public double? WorldPosition_x { get; init; }
        public double? WorldPosition_z { get; init; }
        public bool? InPitlane { get; init; }
    }

    private static RaceState Racing(LiveFrame f, FuelEstimate? fuel = null)
        => new(Key, fuel ?? FuelEstimate.None, At, null, InSession: true)
        {
            Player = new PlayerTelemetry
            {
                Position = f.Position, CurrentLap = f.CurrentLap, CompletedLaps = f.CompletedLaps, LastLapTime = f.LapTimePrevious,
                BestLapTime = f.LapTimeBest, GapAhead = f.GapAhead, GapBehind = f.GapBehind, X = f.WorldPosition_x,
                Z = f.WorldPosition_z, InPitLane = f.InPitlane,
            },
            Info = new SessionInfo
            {
                Game = Key.Game, TrackId = Key.Track, TotalLaps = f.SessionNumberOfLaps, TimeLeft = f.SessionTimeRemaining, Flag = f.Flag,
            },
        };

    private static LiveFrame Frame(int lap = 5) => new()
    {
        Position = 3,
        CurrentLap = lap,
        SessionNumberOfLaps = 20,
        CompletedLaps = lap - 1,
        LapTimePrevious = 83.456,
        LapTimeBest = 82.1,
        GapAhead = 1.234,
        GapBehind = 0.5,
        Flag = RaceFlag.Yellow,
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

        Assert.Contains("Czekam na dane gry z SimHub…", cut.Find("#live-waiting").TextContent);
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
    public void Invalid_reference_lap_is_marked_from_the_service_even_without_a_store()
    {
        // R8: the in-memory session best of a replay (LapId null), with a store that knows nothing and fails.
        _ctx.TelemetryStore.FailLapReads = true;
        _ctx.Telemetry.ReferenceLap = new ReferenceLapInfo(null, 81.0, false, Circle());
        var cut = RenderLive(Racing(Frame()));

        Assert.Contains("nieważne", cut.Find("#reference-invalid").TextContent);
        Assert.NotEmpty(cut.FindAll("#track-map polyline.outline"));
    }

    [Fact]
    public void Valid_reference_lap_has_no_marker()
    {
        _ctx.Telemetry.ReferenceLap = new ReferenceLapInfo(21, 81.0, true, Circle());
        var cut = RenderLive(Racing(Frame()));

        Assert.Empty(cut.FindAll("#reference-invalid"));
    }

    [Fact]
    public void Track_map_draws_reference_outline_car_and_loss_corners()
    {
        _ctx.Telemetry.ReferenceLap = new ReferenceLapInfo(null, 81.0, true, Circle());
        _ctx.Telemetry.LastSummary = new LapSummary(Lap(11, 7, 84.0), 7, 84.0, 0.35,
            [Loss(4, 120, 0.15), Loss(9, 300, 0.10)], []);
        var cut = RenderLive(Racing(Frame()));

        Assert.NotEmpty(cut.FindAll("#track-map polyline.outline"));
        Assert.Single(cut.FindAll("#track-map circle.car"));
        Assert.Equal(2, cut.FindAll("#track-map .corner-mark").Count);
    }

    [Fact]
    public async Task Track_map_follows_a_new_reference_lap_from_the_service()
    {
        var cut = RenderLive(Racing(Frame()));
        Assert.Empty(cut.FindAll("#track-map"));

        _ctx.Telemetry.ReferenceLap = new ReferenceLapInfo(null, 81.0, true, Circle());
        await Task.Run(_ctx.Telemetry.Raise);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#track-map polyline.outline")));
    }

    [Fact]
    public void Failed_reference_change_restores_the_selector_and_shows_a_localized_error()
    {
        _ctx.Telemetry.FailSetReference = new InvalidOperationException("SQLite Error 5: database is locked");
        var cut = RenderLive(Racing(Frame()));

        cut.Find("#reference").Change("record");

        cut.WaitForAssertion(() => Assert.Contains("Nie udało się zmienić odniesienia", cut.Find("#reference-error").TextContent));
        Assert.DoesNotContain("SQLite", cut.Find("#reference-error").TextContent);
        Assert.True(cut.Find("#reference option[value='session-best']").HasAttribute("selected"));
        Assert.False(cut.Find("#reference option[value='record']").HasAttribute("selected"));
    }

    [Fact]
    public void Failed_lap_list_read_is_retried_on_the_next_tick()
    {
        _ctx.TelemetryStore.Laps[11] = Lap(11, 3, 84.0);
        _ctx.TelemetryStore.FailLapReads = true;
        _ctx.Telemetry.LastSummary = new LapSummary(Lap(11, 3, 84.0), 3, 84.0, null, [], []);
        var cut = RenderLive(Racing(Frame()));
        // A failed read causes no render, so WaitForAssertion would never re-check; wait on the counter itself.
        Assert.True(SpinWait.SpinUntil(() => _ctx.TelemetryStore.LapReads >= 1, TimeSpan.FromSeconds(5)));
        Assert.Equal(2, cut.FindAll("#reference option").Count);

        _ctx.TelemetryStore.FailLapReads = false;
        // The 1 Hz tick; repeated because the failed read may still be unwinding when the first one lands.
        cut.WaitForAssertion(() =>
        {
            _ctx.Monitor.Poll();
            Assert.Equal(3, cut.FindAll("#reference option").Count);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Pit_window_says_no_stop_when_the_fuel_lasts_to_the_finish()
    {
        var nearlyNothing = RenderLive(Racing(Frame(lap: 10), new FuelEstimate(20, 2.5, 8, 0.01, 3)));
        Assert.Equal("bez tankowania do mety", nearlyNothing.Find("#pit-window").TextContent.Trim());
    }

    [Fact]
    public void Pit_window_says_no_stop_when_the_pit_lap_is_past_the_last_lap()
    {
        // Pit lap 17 >= 15 laps in the race.
        var cut = RenderLive(Racing(Frame(lap: 10) with { SessionNumberOfLaps = 15 }, new FuelEstimate(20, 2.5, 8, 1.0, 3)));
        Assert.Equal("bez tankowania do mety", cut.Find("#pit-window").TextContent.Trim());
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

    [Fact]
    public void Delta_bar_is_dimmed_with_a_dash_while_in_the_pit_lane()
    {
        _ctx.Telemetry.Delta = new LiveDelta(0.42, 83.9, SessionBest);
        var cut = RenderLive(Racing(Frame() with { InPitlane = true }));

        Assert.Contains("dim", cut.Find("#delta").ClassList);
        Assert.DoesNotContain("loss", cut.Find("#delta").ClassList);
        Assert.Equal("—", cut.Find("#delta-value").TextContent.Trim());
        Assert.Contains("—", cut.Find("#delta-predicted").TextContent);

        _ctx.RaceStream.Publish(Racing(Frame() with { InPitlane = false }));
        cut.WaitForAssertion(() => Assert.DoesNotContain("dim", cut.Find("#delta").ClassList));
        Assert.Equal("+0,420", cut.Find("#delta-value").TextContent.Trim());
    }

    private static PitChief.Telemetry.Field.StandingsView Field(params DriverState[] drivers)
        => new(Key, [.. drivers.Select(d => new PitChief.Telemetry.Field.StandingsRow(d, SectorTimes.Empty, SectorTimes.Empty, SectorTimes.Empty,
            (PitChief.Telemetry.Field.SectorShade.None, PitChief.Telemetry.Field.SectorShade.None, PitChief.Telemetry.Field.SectorShade.None),
            null, 0, []))], SectorTimes.Empty, null);

    private static DriverState Rival(string name, int position, double? gapToPlayer, bool player = false, bool inPit = false) => new()
    {
        Key = name, Name = name, Position = position, GapToPlayer = gapToPlayer, IsPlayer = player, LastLap = 100 + position, InPitLane = inPit,
    };

    [Fact]
    public void Live_page_lists_every_rival_with_gaps_to_the_player()
    {
        // User decision 2026-11-03: every driver, not only the nearest.
        var drivers = Enumerable.Range(1, 20)
            .Select(p => p == 10 ? Rival("Bart", p, null, player: true) : Rival($"R{p}", p, (p - 10) * 1.5, inPit: p == 20))
            .ToArray();
        _ctx.Field.Current = Field(drivers);

        var cut = RenderLive(Racing(Frame()));

        var rows = cut.FindAll("#field-table tbody tr");
        Assert.Equal(20, rows.Count);
        Assert.Equal("R1", rows[0].QuerySelector(".name")!.TextContent.Trim());
        Assert.Equal("−13,500", rows[0].QuerySelector(".gap")!.TextContent.Trim());   // ahead of the player
        Assert.Equal("+1,500", rows[10].QuerySelector(".gap")!.TextContent.Trim());
        Assert.Contains("1:41.000", rows[0].TextContent);
        Assert.Contains("W boksie", rows[19].TextContent);
    }

    [Fact]
    public void Live_rival_table_highlights_the_player()
    {
        _ctx.Field.Current = Field(Rival("A", 1, -2), Rival("Bart", 2, null, player: true), Rival("C", 3, 1));

        var cut = RenderLive(Racing(Frame()));

        var me = cut.Find("#field-table tr.me");
        Assert.Contains("Bart", me.TextContent);
        Assert.Equal("—", me.QuerySelector(".gap")!.TextContent.Trim());
        Assert.Equal("−2,000", cut.Find("#field-table tbody tr").QuerySelector(".gap")!.TextContent.Trim());
        Assert.Single(_ctx.JSInterop.Invocations["pitchiefField.keepInView"]);   // scrolled to once, not on every render
    }
}
