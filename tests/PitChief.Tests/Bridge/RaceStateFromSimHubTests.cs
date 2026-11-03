using PitChief.Bridge.State;
using PitChief.Tests.Fakes;
using static PitChief.Tests.Bridge.SimSnapshots;

namespace PitChief.Tests.Bridge;

/// <summary><see cref="RaceStateBuilder"/> fed with SimHub snapshots: session, player, field and fuel.</summary>
public sealed class RaceStateFromSimHubTests
{
    private readonly FakeClock _clock = new(At);
    private readonly RaceStateBuilder _builder;

    public RaceStateFromSimHubTests() => _builder = new RaceStateBuilder(_clock, new FuelStrategy(), new SessionTracker(_clock));

    /// <summary>Lap 1 skipped, then laps 2 and 3 consume 2.5 each.</summary>
    private void FeedTwoCountedLaps(string sessionId = "s1")
    {
        _builder.Apply(Snap(lap: 1, fuel: 30, sessionId: sessionId));
        _builder.Apply(Snap(lap: 2, fuel: 30, lapTime: 0.1, sessionId: sessionId));
        _builder.Apply(Snap(lap: 3, fuel: 27.5, lapTime: 0.1, sessionId: sessionId));
        _builder.Apply(Snap(lap: 4, fuel: 25, lapTime: 0.1, sessionId: sessionId));
    }

    [Fact]
    public void Snapshot_fills_session_player_field_fuel_and_time()
    {
        var state = _builder.Apply(Snap(drivers: [Driver("A", 1), Driver("Bartek", 2)]));

        Assert.Equal("ks_monza66-junior", state.Session!.Track);
        Assert.Equal(2395.6, state.Info!.TrackLength);
        Assert.Equal(1, state.Player!.CurrentLap);
        Assert.Equal(["A", "Bartek"], state.Drivers.Select(d => d.Name));
        Assert.Equal(30, state.Fuel.FuelLeft);
        Assert.Equal(_clock.UtcNow, state.LastTelemetryAt);
        Assert.True(state.InSession);
    }

    [Fact]
    public void Fuel_is_learned_from_player_laps()
    {
        FeedTwoCountedLaps();

        Assert.Equal(2, _builder.Current.Fuel.SampleLaps);
        Assert.Equal(2.5, _builder.Current.Fuel.AveragePerLap!.Value, 6);
    }

    [Fact]
    public void Session_restart_flag_starts_a_new_session_and_resets_fuel()
    {
        FeedTwoCountedLaps();
        var before = _builder.Current.Session;
        _clock.Advance(TimeSpan.FromSeconds(5));

        var state = _builder.Apply(Snap(lap: 1, fuel: 45, restarted: true));

        Assert.NotEqual(before, state.Session);
        Assert.Equal(0, state.Fuel.SampleLaps);
        Assert.Equal(45, state.Fuel.FuelLeft);
    }

    [Fact]
    public void Switching_game_is_a_new_session_with_new_track_length()
    {
        _builder.Apply(Snap());
        _clock.Advance(TimeSpan.FromSeconds(30));

        var state = _builder.Apply(Snap(game: "LMU", track: "Circuit of the Americas", trackLength: 5497.4, sessionId: "lmu"));

        Assert.Equal("LMU", state.Session!.Game);
        Assert.Equal(5497.4, state.Info!.TrackLength);
    }

    [Fact]
    public void In_session_turns_false_two_seconds_after_the_last_snapshot()
    {
        _builder.Apply(Snap());

        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.True(_builder.Current.InSession);

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(_builder.Current.InSession);
    }

    [Fact]
    public void Unknown_field_keeps_the_previous_drivers()
    {
        // Review I3: one failed leaderboard fetch read as "everyone left".
        _builder.Apply(Snap(drivers: [Driver("A", 1), Driver("Bartek", 2)]));

        var state = _builder.Apply(Snap() with { FieldKnown = false });

        Assert.Equal(["A", "Bartek"], state.Drivers.Select(d => d.Name));
    }

    [Fact]
    public void State_carries_the_snapshot_it_was_built_from()
    {
        // The field service needs the source's packet time and whether this update carried the field.
        var unknown = Snap() with { FieldKnown = false };
        _builder.Apply(Snap(drivers: [Driver("A", 1)]));

        Assert.Same(unknown, _builder.Apply(unknown).Snapshot);
        Assert.Same(unknown, _builder.Apply(new PitChief.Bridge.Spotter.CrewChiefSharedSnapshot(1, 100, 42, 0, [], false)).Snapshot);
    }

    [Fact]
    public void Crewchief_snapshot_keeps_the_simhub_state()
    {
        _builder.Apply(Snap());
        var shm = new PitChief.Bridge.Spotter.CrewChiefSharedSnapshot(1, 100, 42, 0, [], false);

        var state = _builder.Apply(shm);

        Assert.Same(shm, state.CrewChief);
        Assert.Equal(1, state.Player!.CurrentLap);
    }

    [Fact]
    public void Crewchief_snapshot_alone_is_not_a_session()
    {
        var state = _builder.Apply(new PitChief.Bridge.Spotter.CrewChiefSharedSnapshot(1, 100, 42, 0, [], false));

        Assert.False(state.InSession);
        Assert.Null(state.LastTelemetryAt);
    }

    [Fact]
    public void Reset_forgets_the_session()
    {
        _builder.Apply(Snap());
        _builder.Reset();

        Assert.Null(_builder.Current.Session);
        Assert.Empty(_builder.Current.Drivers);
    }
}
