using System.Text.Json;
using PitChief.Bridge.SharedMemory;
using PitChief.Bridge.State;
using PitChief.Bridge.Telemetry;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

public sealed class RaceStateBuilderTests
{
    private readonly FakeClock _clock = new();
    private readonly RaceStateBuilder _builder;

    public RaceStateBuilderTests() => _builder = new RaceStateBuilder(_clock, new FuelStrategy());

    private static SessionKey Key(long start, string type = "Race") =>
        new("pitchief", start, "Le Mans Ultimate", "Le Mans", "Porsche 963", type);

    private static TelemetryMessage Message(long start, int lap, double fuel, string type = "Race") =>
        new(
            Key(start, type),
            new DateTimeOffset(2026, 10, 30, 12, 0, 0, TimeSpan.Zero),
            new Dictionary<string, JsonElement>
            {
                ["CurrentLap"] = JsonSerializer.SerializeToElement(lap),
                ["FuelLeft"] = JsonSerializer.SerializeToElement(fuel),
            });

    private static CrewChiefSharedSnapshot Snapshot() => new(1, 100, 42, 0, [], false);

    /// <summary>Lap 1 skipped, then laps 2 and 3 consume 2.5 each: two counted samples after four lap starts.</summary>
    private void FeedTwoCountedLaps(long start, string firstType = "Race")
    {
        _builder.Apply(Message(start, 1, 30, firstType));
        _builder.Apply(Message(start, 2, 30));
        _builder.Apply(Message(start, 3, 27.5));
        _builder.Apply(Message(start, 4, 25));
    }

    [Fact]
    public void Empty_state_has_no_session_and_is_not_in_session()
    {
        var state = _builder.Current;

        Assert.Same(RaceState.Empty, state);
        Assert.False(state.InSession);
        Assert.Null(state.Session);
    }

    [Fact]
    public void Apply_message_fills_session_frame_fuel_and_time()
    {
        var state = _builder.Apply(Message(1000, 1, 30));

        Assert.Equal(Key(1000), state.Session);
        Assert.Equal(1, state.Frame!.CurrentLap);
        Assert.Equal(30, state.Fuel.FuelLeft);
        Assert.Equal(_clock.UtcNow, state.LastTelemetryAt);
        Assert.True(state.InSession);
        Assert.Equal(state, _builder.Current);
    }

    [Fact]
    public void Apply_snapshot_keeps_telemetry_and_stores_snapshot()
    {
        _builder.Apply(Message(1000, 1, 30));
        var snapshot = Snapshot();

        var state = _builder.Apply(snapshot);

        Assert.Same(snapshot, state.CrewChief);
        Assert.Equal(1, state.Frame!.CurrentLap);
        Assert.Equal(Key(1000), state.Session);
    }

    [Fact]
    public void Apply_snapshot_alone_does_not_make_in_session()
    {
        var state = _builder.Apply(Snapshot());

        Assert.False(state.InSession);
        Assert.Null(state.LastTelemetryAt);
        Assert.NotNull(state.CrewChief);
    }

    [Fact]
    public void New_session_resets_fuel_strategy()
    {
        FeedTwoCountedLaps(1000);
        Assert.Equal(2, _builder.Current.Fuel.SampleLaps);

        var state = _builder.Apply(Message(2000, 1, 50, SessionKey.NewSessionSegment));

        Assert.Equal(0, state.Fuel.SampleLaps);
        Assert.Null(state.Fuel.AveragePerLap);
        Assert.Equal(50, state.Fuel.FuelLeft);
        Assert.Equal(2000, state.Session!.SessionStartUnix);
    }

    [Fact]
    public void Marker_and_following_race_messages_with_same_start_reset_only_once()
    {
        // The NewSession marker is the first message of the session; the Race messages share its start.
        FeedTwoCountedLaps(3000, SessionKey.NewSessionSegment);

        Assert.Equal(2, _builder.Current.Fuel.SampleLaps);
        Assert.Equal(2.5, _builder.Current.Fuel.AveragePerLap!.Value, 6);
    }

    [Fact]
    public void Marker_with_the_current_start_does_not_reset_again()
    {
        FeedTwoCountedLaps(3000);

        var state = _builder.Apply(Message(3000, 4, 25, SessionKey.NewSessionSegment));

        Assert.Equal(2, state.Fuel.SampleLaps);
    }

    [Fact]
    public void InSession_turns_false_2s_after_last_telemetry()
    {
        _builder.Apply(Message(1000, 1, 30));

        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.True(_builder.Current.InSession);

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(_builder.Current.InSession);

        _builder.Apply(Message(1000, 1, 30));
        Assert.True(_builder.Current.InSession);
    }
}
