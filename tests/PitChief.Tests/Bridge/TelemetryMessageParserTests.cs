using System.Text;
using System.Text.Json;
using PitChief.Bridge.Config;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Telemetry;

namespace PitChief.Tests.Bridge;

public sealed class TelemetryMessageParserTests
{
    private const string LmuTopic = "crewchief/pitchief/1761830000/Le Mans Ultimate/Le Mans/Porsche 963/Race";
    private static readonly DateTimeOffset ReceivedAt = new(2026, 10, 30, 12, 0, 0, TimeSpan.Zero);

    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Mqtt");

    private static MqttInbound Inbound(string topic, string json) =>
        new(topic, Encoding.UTF8.GetBytes(json), ReceivedAt);

    private static MqttInbound FromFixture(string fileName)
    {
        using var map = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDir, "fixtures.json")));
        var topic = map.RootElement.GetProperty(fileName).GetString()!;
        return new MqttInbound(topic, File.ReadAllBytes(Path.Combine(FixtureDir, fileName)), ReceivedAt);
    }

    private static TelemetryMessage Parse(MqttInbound inbound)
    {
        Assert.True(TelemetryMessageParser.TryParse(inbound, out var message));
        return message;
    }

    private static TelemetryFrame FrameOf(string telemetryJson) =>
        TelemetryFrame.From(Parse(Inbound(LmuTopic, $$"""{"time":1761830123456,"telemetry":{{telemetryJson}}}""")));

    [Fact]
    public void Parses_topic_into_session_key()
    {
        var message = Parse(Inbound(LmuTopic, """{"time":1,"telemetry":{}}"""));

        Assert.Equal(
            new SessionKey("pitchief", 1761830000, "Le Mans Ultimate", "Le Mans", "Porsche 963", "Race"),
            message.Session);
    }

    [Fact]
    public void Parses_real_assetto_corsa_topic_with_colon_in_track_segment()
    {
        var message = Parse(FromFixture("ac-monza-race-1.json"));

        Assert.Equal("Assetto Corsa (64 bit)", message.Session.Game);
        Assert.Equal("monza:", message.Session.Track);
        Assert.Equal("rss_gtn_protech_96", message.Session.Car);
        Assert.Equal(1793385362, message.Session.SessionStartUnix);
        Assert.Equal("Race", message.Session.SessionType);
    }

    [Fact]
    public void Recognises_NewSession_marker()
    {
        var marker = Parse(FromFixture("ac-monza-newsession-1.json"));
        var race = Parse(FromFixture("ac-monza-race-1.json"));

        Assert.Equal("NewSession", marker.Session.SessionType);
        Assert.True(marker.Session.IsNewSessionMarker);
        Assert.False(race.Session.IsNewSessionMarker);
    }

    [Theory]
    [InlineData("crewchief/pitchief/1761830000/Game/Track/Car")]
    [InlineData("crewchief/pitchief/1761830000/Game/Track/Car/Race/extra")]
    [InlineData("/coach/pitchief")]
    [InlineData("")]
    [InlineData("crewchief")]
    public void Rejects_topic_with_wrong_segment_count(string topic)
    {
        var ok = TelemetryMessageParser.TryParse(Inbound(topic, """{"time":1,"telemetry":{}}"""), out var message);

        Assert.False(ok);
        Assert.Null(message);
    }

    [Theory]
    [InlineData("other/pitchief/1761830000/Game/Track/Car/Race")]
    [InlineData("crewchief/pitchief/notanumber/Game/Track/Car/Race")]
    [InlineData("crewchief/pitchief/1761830000/Game/Track/Car/")]
    public void Rejects_topic_with_invalid_segments(string topic)
    {
        Assert.False(TelemetryMessageParser.TryParse(Inbound(topic, """{"time":1,"telemetry":{}}"""), out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json at all")]
    [InlineData("{\"time\": 1, \"telemetry\": {")]
    [InlineData("""{"time":1,"telemetry":{"Rpms":NaN}}""")]
    [InlineData("[1,2,3]")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("""{"telemetry":{}}""")]
    [InlineData("""{"time":1}""")]
    [InlineData("""{"time":1,"telemetry":[1]}""")]
    [InlineData("""{"time":1,"telemetry":null}""")]
    [InlineData("""{"time":"yesterday","telemetry":{}}""")]
    [InlineData("""{"time":null,"telemetry":{}}""")]
    [InlineData("""{"time":1e99,"telemetry":{}}""")]
    [InlineData("""{"time":-99999999999999999,"telemetry":{}}""")]
    public void Rejects_non_json_or_malformed_payload(string payload)
    {
        var ok = TelemetryMessageParser.TryParse(Inbound(LmuTopic, payload), out var message);

        Assert.False(ok);
        Assert.Null(message);
    }

    [Fact]
    public void Rejects_empty_payload_bytes_and_binary_garbage()
    {
        Assert.False(TelemetryMessageParser.TryParse(new MqttInbound(LmuTopic, ReadOnlyMemory<byte>.Empty, ReceivedAt), out _));
        Assert.False(TelemetryMessageParser.TryParse(new MqttInbound(LmuTopic, new byte[] { 0xFF, 0xFE, 0x00, 0x7B }, ReceivedAt), out _));
    }

    [Fact]
    public void Time_is_converted_from_unix_milliseconds()
    {
        var message = Parse(FromFixture("ac-monza-newsession-1.json"));

        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1793385362521), message.Time);
        Assert.Equal(TimeSpan.Zero, message.Time.Offset);
    }

    [Fact]
    public void Fields_are_cloned_and_survive_payload_buffer_reuse()
    {
        var buffer = Encoding.UTF8.GetBytes("""{"time":1,"telemetry":{"Rpms":4815.0,"CarClass":"GT3"}}""");
        var message = Parse(new MqttInbound(LmuTopic, buffer, ReceivedAt));

        Array.Fill(buffer, (byte)'x');

        Assert.Equal(4815.0, message.Fields["Rpms"].GetDouble());
        Assert.Equal("GT3", message.Fields["CarClass"].GetString());
    }

    [Fact]
    public void Frame_reads_numbers_bools_and_strings()
    {
        var frame = TelemetryFrame.From(Parse(FromFixture("lmu-full.json")));

        Assert.Equal(0.0, frame.Clutch);
        Assert.Equal(0.25, frame.Brake);
        Assert.Equal(0.75, frame.Throttle);
        Assert.Equal(7421.5, frame.Rpms);
        Assert.Equal(4, frame.Gear);
        Assert.Equal(61.25, frame.SpeedMs);
        Assert.Equal(-2.25, frame.WorldPosition_y);
        Assert.Equal(3, frame.CurrentLap);
        Assert.Equal(45.678, frame.CurrentLapTime);
        Assert.Equal(212.345, frame.LapTimePrevious);
        Assert.True(frame.CurrentLapIsValid);
        Assert.False(frame.PreviousLapWasValid);
        Assert.Equal("HYPERCAR", frame.CarClass);
        Assert.Equal(42.75, frame.FuelLeft);
        Assert.Equal(90.0, frame.FuelCapacity);
        Assert.False(frame.InPitlane);
        Assert.Equal(2, frame.Position);
        Assert.Equal(1.5, frame.GapAhead);
        Assert.Equal(10, frame.SessionType);
        Assert.Equal(5, frame.SessionPhase);
        Assert.Equal(1800.5, frame.SessionTimeRemaining);
        Assert.Equal(0, frame.SessionNumberOfLaps);
        Assert.Equal(2, frame.CompletedLaps);
        Assert.Equal(210.111, frame.LapTimeBest);
        Assert.Equal(1, frame.Flag);
    }

    [Fact]
    public void Frame_reads_real_assetto_corsa_capture()
    {
        var frame = TelemetryFrame.From(Parse(FromFixture("ac-monza-race-1.json")));

        Assert.Equal(1.0, frame.Clutch);
        Assert.Equal(0.83199966, frame.Throttle);
        Assert.Equal(5253.0, frame.Rpms);
        Assert.Equal(2, frame.Gear);
        Assert.Equal(22.5160847, frame.SpeedMs);
        Assert.Equal(-202.451416, frame.WorldPosition_x);
        Assert.Equal(0, frame.CurrentLap);
        Assert.Equal(207.054, frame.CurrentLapTime);
        Assert.True(frame.CurrentLapIsValid);
        Assert.True(frame.PreviousLapWasValid);
    }

    [Fact]
    public void Frame_is_null_for_channels_missing_from_the_capture()
    {
        // The M0 capture used the 18 default channels only: everything PitChief added is absent.
        var frame = TelemetryFrame.From(Parse(FromFixture("ac-monza-race-1.json")));

        Assert.Null(frame.CarClass);
        Assert.Null(frame.FuelLeft);
        Assert.Null(frame.FuelCapacity);
        Assert.Null(frame.InPitlane);
        Assert.Null(frame.Position);
        Assert.Null(frame.GapAhead);
        Assert.Null(frame.GapBehind);
        Assert.Null(frame.SessionType);
        Assert.Null(frame.SessionPhase);
        Assert.Null(frame.SessionTimeRemaining);
        Assert.Null(frame.SessionNumberOfLaps);
        Assert.Null(frame.CompletedLaps);
        Assert.Null(frame.LapTimeBest);
        Assert.Null(frame.Flag);
    }

    [Fact]
    public void Frame_tolerates_missing_null_and_nan_fields()
    {
        var frame = FrameOf("""{"Gear":null,"Rpms":"NaN","SpeedMs":18.5}""");

        Assert.Null(frame.FuelLeft);
        Assert.Null(frame.Gear);
        Assert.Null(frame.Rpms);
        Assert.Equal(18.5, frame.SpeedMs);
    }

    [Fact]
    public void Frame_maps_values_of_the_wrong_kind_to_null()
    {
        var frame = FrameOf(
            """{"Rpms":true,"Gear":"3","Brake":{"a":1},"CurrentLapIsValid":1,"InPitlane":"true","CarClass":5,"Position":2.5,"FuelLeft":[1],"Throttle":1e999}""");

        Assert.Null(frame.Rpms);
        Assert.Null(frame.Gear);
        Assert.Null(frame.Brake);
        Assert.Null(frame.CurrentLapIsValid);
        Assert.Null(frame.InPitlane);
        Assert.Null(frame.CarClass);
        Assert.Null(frame.Position);
        Assert.Null(frame.FuelLeft);
        Assert.Null(frame.Throttle);
    }

    [Fact]
    public void Frame_accepts_integral_numbers_written_with_a_decimal_point_for_int_fields()
    {
        var frame = FrameOf("""{"Gear":3.0,"CurrentLap":7.0,"Flag":0}""");

        Assert.Equal(3, frame.Gear);
        Assert.Equal(7, frame.CurrentLap);
        Assert.Equal(0, frame.Flag);
    }

    [Theory]
    [InlineData("GapAhead")]
    [InlineData("GapBehind")]
    [InlineData("LapTimeBest")]
    [InlineData("LapTimePrevious")]
    public void Frame_maps_negative_sentinel_to_null(string field)
    {
        var frame = FrameOf($$"""{"{{field}}":-1.0}""");

        Assert.Null(typeof(TelemetryFrame).GetProperty(field)!.GetValue(frame));
    }

    [Theory]
    [InlineData("GapAhead")]
    [InlineData("GapBehind")]
    [InlineData("LapTimeBest")]
    [InlineData("LapTimePrevious")]
    public void Frame_keeps_zero_and_positive_values_for_sentinel_fields(string field)
    {
        Assert.Equal(0.0, typeof(TelemetryFrame).GetProperty(field)!.GetValue(FrameOf($$"""{"{{field}}":0.0}""")));
        Assert.Equal(2.5, typeof(TelemetryFrame).GetProperty(field)!.GetValue(FrameOf($$"""{"{{field}}":2.5}""")));
    }

    [Fact]
    public void Frame_does_not_apply_sentinel_to_other_fields()
    {
        // CurrentLapTime is -1 before the first lap starts; only the four documented fields are normalised.
        var frame = TelemetryFrame.From(Parse(FromFixture("ac-monza-newsession-1.json")));

        Assert.Equal(-1.0, frame.CurrentLapTime);
        Assert.Null(frame.LapTimePrevious);
    }

    [Fact]
    public void Frame_has_exactly_one_property_per_telemetry_field()
    {
        var properties = typeof(TelemetryFrame)
            .GetProperties()
            .Where(p => p.DeclaringType == typeof(TelemetryFrame) && p.Name != "EqualityContract")
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal);
        var channels = TelemetryChannels.All.Select(c => c.TelemetryField).Order(StringComparer.Ordinal);

        Assert.Equal(channels, properties);
    }

    [Fact]
    public void Frame_from_empty_telemetry_is_all_null()
    {
        var frame = FrameOf("{}");

        foreach (var channel in TelemetryChannels.All)
            Assert.Null(typeof(TelemetryFrame).GetProperty(channel.TelemetryField)!.GetValue(frame));
    }
}
