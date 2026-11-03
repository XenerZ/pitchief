using PitChief.Bridge.State;
using PitChief.Tests.Fakes;
using static PitChief.Tests.Bridge.SimSnapshots;

namespace PitChief.Tests.Bridge;

/// <summary>Which SimHub snapshots belong to one session (the identity laps and fuel are kept under).</summary>
public sealed class SessionTrackerTests
{
    private readonly FakeClock _clock = new(At);
    private readonly SessionTracker _tracker;

    public SessionTrackerTests() => _tracker = new SessionTracker(_clock);

    [Fact]
    public void Key_is_driver_game_track_car_and_session_type()
    {
        var key = _tracker.Track(Snap());

        Assert.Equal(new("Bartek", At.ToUnixTimeSeconds(), "AssettoCorsa", "ks_monza66-junior", "Mazda MX5 Cup", "RACE"), key);
    }

    [Fact]
    public void Same_session_keeps_its_start_time()
    {
        var first = _tracker.Track(Snap(lap: 1));
        _clock.Advance(TimeSpan.FromMinutes(3));

        Assert.Equal(first, _tracker.Track(Snap(lap: 3, lapTime: 50)));
    }

    [Fact]
    public void Restart_flag_starts_a_new_session_once()
    {
        var first = _tracker.Track(Snap());
        _clock.Advance(TimeSpan.FromSeconds(5));

        var restarted = _tracker.Track(Snap(restarted: true));
        _clock.Advance(TimeSpan.FromSeconds(1));

        Assert.NotEqual(first.SessionStartUnix, restarted.SessionStartUnix);
        Assert.Equal(restarted, _tracker.Track(Snap(restarted: true)));   // the flag stays up for a while
    }

    [Fact]
    public void Lap_time_going_back_on_lap_one_is_a_new_session()
    {
        var first = _tracker.Track(Snap(lap: 1, lapTime: 40));
        _clock.Advance(TimeSpan.FromSeconds(2));

        Assert.NotEqual(first, _tracker.Track(Snap(lap: 1, lapTime: 1)));
    }

    [Fact]
    public void Clock_reset_a_packet_before_the_lap_number_is_the_same_session()
    {
        // Review 2 I1 (both step 0 recordings): at the end of lap 1 the clock and the distance reset one packet before
        // CurrentLap changes.
        var first = _tracker.Track(Snap(lap: 1, lapTime: 69.0) with { Player = Snap().Player! with { CurrentLap = 1, CurrentLapTime = 69.0, LapDistance = 2390 } });
        var line = _tracker.Track(Snap() with { Player = Snap().Player! with { CurrentLap = 1, CurrentLapTime = 0.003, LapDistance = 2.2 } });

        Assert.Equal(first, line);
    }

    [Fact]
    public void Lap_time_reset_at_a_new_lap_is_the_same_session()
    {
        var first = _tracker.Track(Snap(lap: 2, lapTime: 80));
        Assert.Equal(first, _tracker.Track(Snap(lap: 3, lapTime: 0.1)));
    }

    [Fact]
    public void Switching_game_is_a_new_session()
    {
        var ac = _tracker.Track(Snap());
        _clock.Advance(TimeSpan.FromSeconds(30));

        var lmu = _tracker.Track(Snap(game: "LMU", track: "Circuit of the Americas", car: "Team WRT 2026", sessionType: "Practice"));

        Assert.NotEqual(ac.SessionStartUnix, lmu.SessionStartUnix);
        Assert.Equal("LMU", lmu.Game);
    }

    [Fact]
    public void New_source_session_id_is_a_new_session()
    {
        var first = _tracker.Track(Snap(sessionId: "a"));
        Assert.NotEqual(first, _tracker.Track(Snap(sessionId: "b")));
    }

    [Fact]
    public void Two_sessions_in_the_same_second_get_different_starts()
    {
        var first = _tracker.Track(Snap(sessionId: "a"));
        Assert.NotEqual(first.SessionStartUnix, _tracker.Track(Snap(sessionId: "b")).SessionStartUnix);
    }
}
