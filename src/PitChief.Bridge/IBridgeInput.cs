namespace PitChief.Bridge;

/// <summary>
/// Entry points that feed the bridge. It only enqueues (cheap, thread-safe, never throw); processing happens on the
/// bridge's single consumer. Used by the SimHub source and the recording replayer.
/// </summary>
public interface IBridgeInput
{
    /// <summary>Feeds one SimHub update: the raw <c>/api/GetGamedata</c> response and, when fetched, <c>/api/GetLeaderboarddata</c>.</summary>
    void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt);
}
