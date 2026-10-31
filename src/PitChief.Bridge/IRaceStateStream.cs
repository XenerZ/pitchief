using PitChief.Bridge.State;

namespace PitChief.Bridge;

/// <summary>Live <see cref="RaceState"/> as seen by UI, phone and diagnostics consumers.</summary>
public interface IRaceStateStream
{
    /// <summary>The latest state (<see cref="RaceState.InSession"/> evaluated at read time). Safe from any thread.</summary>
    RaceState Current { get; }

    /// <summary>
    /// Subscribes to state changes. At most <paramref name="maxHz"/> states per second are delivered: the newest
    /// state wins and intermediate ones are skipped, but a skipped newest state is still delivered once the rate
    /// limit allows. <paramref name="maxHz"/> &lt;= 0 delivers every state. The current state is not replayed on
    /// subscribe (read <see cref="Current"/>). The callback runs on the bridge's consumer thread: it must return
    /// quickly and marshal to its own thread (e.g. the UI dispatcher). Exceptions it throws are swallowed.
    /// Dispose the result to unsubscribe; a delivery already in progress on the consumer thread may still complete.
    /// </summary>
    IDisposable Subscribe(Action<RaceState> onState, double maxHz);
}
