using PitChief.Bridge;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.SharedMemory;
using PitChief.Bridge.State;
using PitChief.Core;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Bridge;

public sealed class BridgeHeartbeatTests
{
    private sealed class NoSharedMemory : ISharedMemorySource
    {
        public CrewChiefSharedSnapshot? TryRead() => null;
    }

    private static BridgeService NewService(FakeClock clock) =>
        new(new MqttBrokerHost(clock), new NoSharedMemory(), new RaceStateBuilder(clock, new FuelStrategy()),
            new RadioLog(), clock);

    private static CrewChiefSharedSnapshot Snapshot(int status, long ticks) => new(status, 40, ticks, 0, [], false);

    [Fact]
    public void Without_any_snapshot_there_is_no_heartbeat()
    {
        IHeartbeatSource heartbeat = NewService(new FakeClock());

        Assert.Null(heartbeat.TickCount);
        Assert.False(heartbeat.TickExpected);
    }

    [Fact]
    public void Heartbeat_expects_ticks_while_crewchief_reports_updating()
    {
        var service = NewService(new FakeClock());
        IHeartbeatSource heartbeat = service;

        // Status 1: CrewChief has not connected to a game yet; tickCount stays 0 and must not be required to move.
        service.OnSharedMemory(Snapshot(status: 1, ticks: 0));
        service.ProcessPending();
        Assert.Equal(0, heartbeat.TickCount);
        Assert.False(heartbeat.TickExpected);

        // Status 2: updating.
        service.OnSharedMemory(Snapshot(status: 2, ticks: 25));
        service.ProcessPending();
        Assert.Equal(25, heartbeat.TickCount);
        Assert.True(heartbeat.TickExpected);

        service.OnSharedMemory(Snapshot(status: 2, ticks: 50));
        service.ProcessPending();
        Assert.Equal(50, heartbeat.TickCount);
        Assert.True(heartbeat.TickExpected);

        // Status 0 (disconnected).
        service.OnSharedMemory(Snapshot(status: 0, ticks: 50));
        service.ProcessPending();
        Assert.False(heartbeat.TickExpected);
    }

    [Fact]
    public void Heartbeat_stays_expected_after_game_closes_while_status_remains_updating()
    {
        var clock = new FakeClock();
        var service = NewService(clock);
        service.OnSharedMemory(Snapshot(2, 100));
        service.ProcessPending();

        // MQTT silence (game closed) does not change the expectation: CrewChief keeps ticking at status 2.
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True(service.TickExpected);
        Assert.Equal(100, service.TickCount);
    }

    [Fact]
    public void Missing_shared_memory_region_clears_the_heartbeat()
    {
        var service = NewService(new FakeClock());
        service.OnSharedMemory(Snapshot(2, 100));
        service.ProcessPending();
        Assert.True(service.TickExpected);

        service.OnSharedMemory(null);
        service.ProcessPending();

        Assert.Null(service.TickCount);
        Assert.False(service.TickExpected);
        Assert.Null(service.Stats.LastTickCount);
    }

    [Fact]
    public void Heartbeat_reflects_only_processed_input()
    {
        var service = NewService(new FakeClock());

        service.OnSharedMemory(Snapshot(2, 5));
        Assert.Null(service.TickCount);

        service.ProcessPending();
        Assert.Equal(5, service.TickCount);
    }
}
