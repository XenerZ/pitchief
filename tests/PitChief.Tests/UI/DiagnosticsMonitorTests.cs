using PitChief.Core.Race;
using PitChief.UI;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class DiagnosticsMonitorTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    [Fact]
    public async Task Reports_the_bridge_once_started()
    {
        var monitor = _ctx.Monitor;
        monitor.Poll();
        Assert.False(monitor.Current.BridgeRunning);

        await _ctx.Bridge.StartAsync(CancellationToken.None);
        monitor.Poll();

        Assert.True(monitor.Current.BridgeRunning);
        Assert.Null(monitor.Current.BridgeError);
    }

    [Fact]
    public async Task Reports_simhub_and_its_game()
    {
        _ctx.SimHub.State = SimSourceState.NoGame;
        await _ctx.StartBridgeAsync();
        var monitor = _ctx.Monitor;
        monitor.Poll();

        Assert.Equal(SimSourceState.NoGame, monitor.Current.SimHub);
        Assert.Null(monitor.Current.SimHubGame);
        Assert.Equal(0, monitor.Current.DriverCount);
    }

    [Fact]
    public void Reading_carries_the_telemetry_store_state()
    {
        var monitor = _ctx.Monitor;
        monitor.Poll();
        Assert.Equal(PitChief.Telemetry.Storage.TelemetryStoreProblem.None, monitor.Current.TelemetryStore);

        _ctx.TelemetryStore.Problem = PitChief.Telemetry.Storage.TelemetryStoreProblem.WriteFailed;
        monitor.Poll();

        Assert.Equal(PitChief.Telemetry.Storage.TelemetryStoreProblem.WriteFailed, monitor.Current.TelemetryStore);
    }
}
