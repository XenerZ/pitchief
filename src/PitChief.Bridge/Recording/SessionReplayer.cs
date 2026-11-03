using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PitChief.Core;

namespace PitChief.Bridge.Recording;

/// <summary>Feeds a <c>.pcrec</c> file back into an <see cref="IBridgeInput"/>.</summary>
public sealed class SessionReplayer(IClock? clock = null)
{
    private readonly IClock _clock = clock ?? new SystemClock();

    /// <summary>CrewChief MQTT events the last replay skipped (recordings made before SimHub).</summary>
    public int SkippedLegacy { get; private set; }

    /// <summary>
    /// Replays all complete events. <paramref name="speed"/> &gt; 0 waits (event time delta / speed) between events;
    /// &lt;= 0 does not wait. A truncated file replays its complete lines and then stops without throwing.
    /// Cancellation propagates. Returns the number of events delivered.
    /// </summary>
    public async Task<int> ReplayAsync(string path, IBridgeInput target, double speed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        var count = 0;
        SkippedLegacy = 0;
        long previousMs = 0;
        RecordedEvent? gameData = null;   // a SimHub game-data event waits for its field (the next event, same time)

        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, new UTF8Encoding(false));

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            string? line;
            try
            {
                line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException)
            {
                break; // truncated or corrupt tail
            }

            if (line is null) break;
            if (!TryParse(line, out var ev)) break; // partial last line

            if (ev.Kind == RecordedEvent.SimHubLeaderboardKind)
            {
                if (gameData is not null)
                {
                    target.OnSimHub(gameData.Payload, ev.Payload, _clock.UtcNow);
                    gameData = null;
                    count++;
                }

                continue;
            }

            if (gameData is not null)
            {
                target.OnSimHub(gameData.Payload, null, _clock.UtcNow);
                gameData = null;
                count++;
            }

            if (speed > 0 && ev.TimeMs > previousMs)
                await Task.Delay(TimeSpan.FromMilliseconds((ev.TimeMs - previousMs) / speed), ct).ConfigureAwait(false);
            previousMs = Math.Max(previousMs, ev.TimeMs);

            if (ev.Kind == RecordedEvent.SimHubKind)
            {
                gameData = ev;
                continue;
            }

            if (ev.Kind == RecordedEvent.MqttKind)
            {
                // CrewChief MQTT telemetry from before SimHub: nothing reads it any more.
                SkippedLegacy++;
                continue;
            }

            if (!Deliver(ev, target)) break;
            count++;
        }

        if (gameData is not null)
        {
            target.OnSimHub(gameData.Payload, null, _clock.UtcNow);
            count++;
        }

        return count;
    }

    private bool Deliver(RecordedEvent ev, IBridgeInput target)
    {
        try
        {
            switch (ev.Kind)
            {
                case RecordedEvent.SharedMemoryKind:
                    target.OnSharedMemory(RecordedEvent.DeserializeSnapshot(ev.Payload));
                    return true;
                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParse(string line, out RecordedEvent ev)
    {
        ev = null!;
        try
        {
            var parsed = JsonSerializer.Deserialize<RecordedEvent>(line, RecordedEvent.Json);
            if (parsed is null || parsed.Payload is null || parsed.Kind is null) return false;
            ev = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
