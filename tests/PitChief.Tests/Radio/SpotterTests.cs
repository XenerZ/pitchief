using PitChief.Core.Radio;
using PitChief.Telemetry.Radio;
using static PitChief.Tests.Radio.RadioScenes;

namespace PitChief.Tests.Radio;

public sealed class SpotterTests
{
    private readonly Spotter _spotter = new();

    // Every scene first drives 3 s alone (past the quiet start), then the rival appears.
    private const double Settle = 3;

    [Fact]
    public void A_car_alongside_on_the_left_gives_left_then_clear()
    {
        // Alongside on the left (x = -3) from 3 s to 5 s, then it drops 20 m back.
        var calls = Drive(_spotter, 7, (t, z) => t < Settle ? [] : [Rival("a", -3, t < 5 ? z : z - 20, 40)]);

        Assert.Equal([PhraseIds.SpotLeft, PhraseIds.SpotClearLeft], calls.Select(c => c.Id));
        Assert.InRange(calls[0].T, Settle, Settle + 0.1);
        Assert.InRange(calls[1].T, 5.3, 5.5);
    }

    [Fact]
    public void Calls_are_spotter_priority()
    {
        _spotter.Update(State(0, 0, 40, []));
        var calls = new List<RadioCall>();
        for (var t = 0.033; t < 4; t += 0.033) calls.AddRange(_spotter.Update(State(t, 40 * t, 40, t < Settle ? [] : [Rival("a", 3, 40 * t, 40)])));

        Assert.Single(calls);
        Assert.Equal(PhraseIds.SpotRight, ((Phrase)calls[0].Parts[0]).Id);
        Assert.Equal(RadioPriority.Spotter, calls[0].Priority);
    }

    [Fact]
    public void Cars_on_both_sides_give_three_wide()
    {
        var calls = Drive(_spotter, 6, (t, z) => t < Settle ? [] : t < 5 ? [Rival("a", -3, z, 40), Rival("b", 3, z, 40)] : [Rival("a", -3, z - 30, 40), Rival("b", 3, z - 30, 40)]);

        Assert.Equal([PhraseIds.SpotThreeWide, PhraseIds.SpotClear], calls.Select(c => c.Id));
    }

    [Fact]
    public void A_long_overlap_repeats_still_left_every_three_seconds()
    {
        var calls = Drive(_spotter, 10, (t, z) => t < Settle ? [] : [Rival("a", -3, z, 40)]);

        Assert.Equal([PhraseIds.SpotLeft, PhraseIds.SpotStill, PhraseIds.SpotStill], calls.Select(c => c.Id));
        Assert.InRange(calls[1].T - calls[0].T, 2.95, 3.1);
    }

    [Fact]
    public void A_brief_touch_under_half_a_second_says_no_clear()
    {
        var calls = Drive(_spotter, 6, (t, z) => t is >= Settle and < Settle + 0.3 ? [Rival("a", -3, z, 40)] : [Rival("a", -3, z - 30, 40)]);

        Assert.Equal([PhraseIds.SpotLeft], calls.Select(c => c.Id));
    }

    [Fact]
    public void An_overtake_from_behind_says_right_once()
    {
        // The rival, 2 m/s faster, starts 12 m behind on the right: alongside from 6.75 s to 11.75 s (5 s).
        var calls = Drive(_spotter, 16, (t, z) => t < Settle ? [] : [Rival("a", 3, z - 12 + 2 * (t - Settle), 42)]);

        Assert.Equal([PhraseIds.SpotRight, PhraseIds.SpotStill, PhraseIds.SpotClearRight], calls.Select(c => c.Id));
    }

    [Fact]
    public void Silent_in_the_pit_lane_below_30_kmh_and_at_session_start()
    {
        Assert.Empty(Drive(new Spotter(), 1.5, (_, z) => [Rival("a", -3, z, 40)]));
        Assert.Empty(Drive(new Spotter(), 6, (t, z) => t < Settle ? [] : [Rival("a", -3, z, 40)], pitLane: _ => true));
        Assert.Empty(Drive(new Spotter(), 6, (t, z) => t < Settle ? [] : [Rival("a", -3, z, 8)], speed: 8));
    }

    [Fact]
    public void Repeated_leaderboard_positions_do_not_flicker_clear()
    {
        // The rival's position changes only every third sample (SimHub's leaderboard at ~10 Hz, AC repeats it).
        var held = (Z: 0.0, Step: -1);
        var step = 0;
        var calls = Drive(_spotter, 8, (t, z) =>
        {
            step++;
            if (t < Settle) return [];
            if (held.Step < 0 || step - held.Step >= 3) held = (z, step);
            return [Rival("a", -3, held.Z)];
        }, speed: 50);

        Assert.Equal(PhraseIds.SpotLeft, calls[0].Id);
        Assert.Single(calls, c => c.Id == PhraseIds.SpotLeft);
        Assert.DoesNotContain(calls, c => c.Id is PhraseIds.SpotClear or PhraseIds.SpotClearLeft);
    }

    [Fact]
    public void A_parked_car_or_a_car_in_the_pit_lane_beside_the_track_is_ignored()
    {
        // A parked car 3 m to the left of the line and a car in the pit lane alongside: the player passes both.
        var calls = Drive(_spotter, 8, (t, z) => t < Settle ? [] : [Rival("parked", -3, 200), Rival("pit", 4, z, 40, pitLane: true)]);

        Assert.Empty(calls);
    }

    [Fact]
    public void A_car_that_stopped_dead_beside_the_track_is_ignored()
    {
        // Final review: the rival, ahead at 30 m/s, stops dead 3 m left of the line at z = 250 at 5 s (a crash). The
        // player (40 m/s) passes it at 6.25 s. Its last speed must not keep it "moving" 0.3 s ahead of where it sits.
        var calls = Drive(_spotter, 9, (t, _) => [Rival("crashed", -3, Math.Min(100 + 30 * t, 250))]);

        Assert.DoesNotContain(calls, c => c.T > 5.5);
    }

    [Fact]
    public void A_live_speed_from_the_game_wins_over_the_last_measured_one()
    {
        // LMU gives rival speeds: at 4 s the rival (60 m/s, ahead) stops at z = 180 and the game says 0 m/s. The player
        // reaches it at 4.5 s; no call may come from its last measured 60 m/s.
        var calls = Drive(_spotter, 8, (t, _) => t < Settle ? [] : t < 4 ? [Rival("a", -3, 120 + 60 * (t - 3), 60)] : [Rival("a", -3, 180, 0)]);

        Assert.DoesNotContain(calls, c => c.T > 4.2);
    }

    [Fact]
    public void A_teleport_resets_without_clear()
    {
        var calls = Drive(_spotter, 8, (t, z) => t < 6 ? (t < Settle ? [] : [Rival("a", -3, z, 40)]) : [Rival("a", -3, 0, 40)],
            playerZ: t => t < 6 ? 40 * t : 5000 + 40 * t);

        Assert.Equal([PhraseIds.SpotLeft], calls.Select(c => c.Id));
    }

    [Fact]
    public void A_new_session_starts_quiet_again()
    {
        Drive(_spotter, 4, (_, _) => []);
        _spotter.Reset();

        Assert.Empty(Drive(_spotter, 1.5, (_, z) => [Rival("a", -3, z, 40)], from: 4));
    }
}
