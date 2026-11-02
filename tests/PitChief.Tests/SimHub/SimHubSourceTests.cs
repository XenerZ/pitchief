using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using PitChief.Core.Race;
using PitChief.SimHub;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.SimHub;

/// <summary>Polling SimHub: one request at a time, new packets only, state and rate from what SimHub answers.</summary>
public sealed class SimHubSourceTests : IAsyncDisposable
{
    private readonly FakeSimHubHandler _handler = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 11, 2, 21, 0, 0, TimeSpan.Zero));
    private readonly List<TimeSpan> _delays = [];
    private readonly List<SimSnapshot> _snapshots = [];
    private readonly SimHubSource _source;
    private DateTimeOffset _packet = new(2026, 11, 2, 21, 0, 0, TimeSpan.FromHours(1));

    public SimHubSourceTests()
    {
        _source = new SimHubSource(new HttpClient(_handler), () => new Uri("http://127.0.0.1:8888"), _clock,
            NullLogger<SimHubSource>.Instance, (d, _) => { _delays.Add(d); return Task.CompletedTask; });
        _source.Snapshot += _snapshots.Add;
        ServeTrack();
    }

    public ValueTask DisposeAsync() => _source.DisposeAsync();

    // The AC track fixture with a PacketTime that the test moves forward.
    private void ServeTrack()
        => _handler.Respond = path => path switch
        {
            "/api/GetGamedata" => WithPacket(SimHubParserTests.Fixture("ac-track.gamedata.json")),
            "/api/GetLeaderboarddata" => SimHubParserTests.Fixture("ac-track.leaderboard.json"),
            _ => null,
        };

    private string WithPacket(string json)
    {
        var node = JsonNode.Parse(json)!;
        node["NewData"]!["PacketTime"] = _packet.ToString("O");
        return node.ToJsonString();
    }

    private async Task PollAsync(int times = 1, double packetStepMs = 100)
    {
        for (var i = 0; i < times; i++)
        {
            await _source.PollOnceAsync(CancellationToken.None);
            _packet = _packet.AddMilliseconds(packetStepMs);
            _clock.Advance(TimeSpan.FromMilliseconds(packetStepMs));
        }
    }

    [Fact]
    public async Task Live_response_raises_snapshot_once_per_packet()
    {
        await _source.PollOnceAsync(CancellationToken.None);
        await _source.PollOnceAsync(CancellationToken.None);   // same PacketTime

        Assert.Single(_snapshots);
        Assert.Equal(SimSourceState.Live, _source.State);
        Assert.Equal(6, _snapshots[0].Drivers.Count);
    }

    [Fact]
    public async Task Leaderboard_is_fetched_only_for_new_packets()
    {
        await _source.PollOnceAsync(CancellationToken.None);
        await _source.PollOnceAsync(CancellationToken.None);

        Assert.Single(_handler.Requests, "/api/GetLeaderboarddata");
    }

    [Fact]
    public async Task Refused_connection_is_unavailable_and_retries_every_2_s()
    {
        _handler.Respond = _ => null;

        await _source.PollOnceAsync(CancellationToken.None);

        Assert.Equal(SimSourceState.Unavailable, _source.State);
        Assert.Equal(TimeSpan.FromSeconds(2), _source.NextDelay);
    }

    [Fact]
    public async Task Interval_follows_detected_rate()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(50), _source.NextDelay);   // 20 Hz before anything is known

        await PollAsync(25, 100);
        Assert.Equal(10, _source.UpdateHz);
        Assert.Equal(1000 / 15.0, _source.NextDelay.TotalMilliseconds, 1);

        await PollAsync(150, 1000 / 60.0);
        Assert.Equal(60, _source.UpdateHz);
        Assert.Equal(1000 / 90.0, _source.NextDelay.TotalMilliseconds, 1);
    }

    [Fact]
    public async Task Simhub_closing_mid_session_goes_unavailable_then_recovers()
    {
        var states = new List<SimSourceState>();
        _source.StateChanged += () => states.Add(_source.State);
        await PollAsync();

        _handler.Respond = _ => null;
        await PollAsync();
        ServeTrack();
        await PollAsync();

        Assert.Equal([SimSourceState.Live, SimSourceState.Unavailable, SimSourceState.Live], states);
        Assert.Equal(2, _snapshots.Count);
    }

    [Fact]
    public async Task Pause_longer_than_two_seconds_keeps_snapshots_flowing()
    {
        await PollAsync(20, 100);
        _packet = _packet.AddSeconds(5);
        _clock.Advance(TimeSpan.FromSeconds(5));
        await PollAsync(20, 100);

        Assert.Equal(40, _snapshots.Count);
        Assert.Equal(10, _source.UpdateHz);
        Assert.InRange(_source.NextDelay, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(200));
    }

    [Fact]
    public async Task Failed_field_fetch_marks_the_field_unknown()
    {
        _handler.Respond = path => path == "/api/GetGamedata" ? WithPacket(SimHubParserTests.Fixture("ac-track.gamedata.json")) : null;

        await _source.PollOnceAsync(CancellationToken.None);

        Assert.False(Assert.Single(_snapshots).FieldKnown);
    }

    [Fact]
    public async Task Missing_fields_for_5_s_is_format_changed()
    {
        await PollAsync();
        _handler.Respond = _ => "{\"NewData\":{\"Throttle\":1},\"GameRunning\":true}";

        await PollAsync(40, 100);   // 4 s
        Assert.Equal(SimSourceState.Live, _source.State);

        await PollAsync(15, 100);
        Assert.Equal(SimSourceState.FormatChanged, _source.State);
    }

    [Fact]
    public async Task Menu_response_is_no_game()
    {
        _handler.Respond = path => path == "/api/GetGamedata" ? SimHubParserTests.Fixture("ac-menu.gamedata.json") : null;

        await _source.PollOnceAsync(CancellationToken.None);

        Assert.Equal(SimSourceState.NoGame, _source.State);
        Assert.Empty(_snapshots);
    }

    [Fact]
    public async Task Field_failure_still_gives_the_player()
    {
        _handler.Respond = path => path == "/api/GetGamedata" ? WithPacket(SimHubParserTests.Fixture("ac-track.gamedata.json")) : null;

        await _source.PollOnceAsync(CancellationToken.None);

        Assert.NotNull(Assert.Single(_snapshots).Player);
        Assert.Empty(_snapshots[0].Drivers);
    }

    [Fact]
    public async Task Slow_response_never_overlaps()
    {
        var handler = new FakeSimHubHandler { Delay = TimeSpan.FromMilliseconds(150), Respond = _handler.Respond };
        await using var source = new SimHubSource(new HttpClient(handler), () => new Uri("http://127.0.0.1:8888"),
            new PitChief.Core.SystemClock(), NullLogger<SimHubSource>.Instance);

        using var cts = new CancellationTokenSource();
        await source.StartAsync(cts.Token);
        await Task.Delay(800);
        await cts.CancelAsync();

        Assert.True(handler.Requests.Count >= 3);
        Assert.Equal(1, handler.MaxConcurrent);
    }
}
