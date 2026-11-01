using PitChief.Bridge.Telemetry;
using PitChief.Telemetry.Storage;

namespace PitChief.Tests.Telemetry;

public class SessionContinuityTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static StoredSession Last(string type = "Practice")
        => new(1, "AC", "Monza", "GT3", type, "Bart", T0.AddMinutes(-30), T0, 3, 90);

    private static SessionKey Key(string car = "GT3", string type = "Practice", string driver = "Other", long start = 999)
        => new(driver, start, "AC", "Monza", car, type);

    [Fact]
    public void Same_identity_within_window_continues_even_with_other_start_and_driver()
        => Assert.True(SessionContinuity.Continues(Last(), Key(), T0.AddMinutes(4)));

    [Fact]
    public void Exactly_at_window_continues_and_past_it_does_not()
    {
        Assert.True(SessionContinuity.Continues(Last(), Key(), T0 + SessionContinuity.Window));
        Assert.False(SessionContinuity.Continues(Last(), Key(), T0 + SessionContinuity.Window + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Other_car_or_type_does_not_continue()
    {
        Assert.False(SessionContinuity.Continues(Last(), Key(car: "Mini"), T0.AddMinutes(1)));
        Assert.False(SessionContinuity.Continues(Last(), Key(type: "Race"), T0.AddMinutes(1)));
    }

    [Fact]
    public void NewSession_marker_matches_any_type()
        => Assert.True(SessionContinuity.Continues(Last("Race"), Key(type: SessionKey.NewSessionSegment), T0.AddMinutes(1)));
}
