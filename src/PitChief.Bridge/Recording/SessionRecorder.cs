using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.Spotter;
using PitChief.Core;

namespace PitChief.Bridge.Recording;

/// <summary>
/// Records every bridge input to a <c>.pcrec</c> file (GZip of JSON Lines, one <see cref="RecordedEvent"/> per line).
/// Inputs only enqueue onto the recorder's own channel; a writer task does the I/O, so the broker's hot path never blocks.
/// </summary>
/// <remarks>
/// Default folder: <see cref="AppPaths.RecordingsFolder"/>. This is a long-lived streaming gzip file, so it deliberately
/// does not go through <c>AtomicFile</c> (a temp-file swap makes no sense for an append stream).
/// On any write failure (also while flushing/closing) the recorder stops recording, drops further input and exposes the
/// error in <see cref="Fault"/>; <see cref="StopAsync"/> never throws for it. A later <see cref="StartAsync"/> clears it.
/// </remarks>
public sealed class SessionRecorder : IBridgeInput, IAsyncDisposable
{
    /// <summary>One recording run; read once per input so the hot path needs no lock.</summary>
    private sealed record Run(Channel<RecordedEvent> Channel, DateTimeOffset StartedAt);

    private readonly IClock _clock;
    private readonly Func<string, Stream> _openStream;
    private readonly object _gate = new();
    private volatile Run? _active;
    private Task? _writer;
    private Exception? _fault;

    public SessionRecorder(IClock clock)
        : this(clock, path => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
    {
    }

    /// <summary>Test seam: lets tests supply a stream that fails.</summary>
    internal SessionRecorder(IClock clock, Func<string, Stream> openStream)
    {
        _clock = clock;
        _openStream = openStream;
    }

    public bool IsRecording => _active is not null;

    /// <summary>The error that stopped the last recording, or null. Cleared by <see cref="StartAsync"/>.</summary>
    public Exception? Fault => Volatile.Read(ref _fault);

    public Task StartAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            if (_active is not null)
                throw new InvalidOperationException("A recording is already in progress.");

            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            var stream = _openStream(path);
            var channel = Channel.CreateUnbounded<RecordedEvent>(
                new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
            var run = new Run(channel, _clock.UtcNow);
            Volatile.Write(ref _fault, null);
            _active = run;
            _writer = Task.Run(() => WriteAsync(run, stream));
        }

        return Task.CompletedTask;
    }

    /// <summary>Flushes and closes the file. Does not throw for write failures; inspect <see cref="Fault"/>.</summary>
    public async Task StopAsync()
    {
        Run? run;
        Task? writer;
        lock (_gate)
        {
            run = _active;
            writer = _writer;
            _active = null;
            _writer = null;
        }

        if (writer is null) return;
        run?.Channel.Writer.TryComplete();
        await writer.ConfigureAwait(false);
    }

    public void OnMqtt(MqttInbound inbound)
    {
        if (inbound is null || _active is not { } run) return;
        Enqueue(run, RecordedEvent.MqttKind, inbound.Topic, Encoding.UTF8.GetString(inbound.Payload.Span));
    }

    public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot)
    {
        if (_active is not { } run) return;
        Enqueue(run, RecordedEvent.SharedMemoryKind, null, RecordedEvent.SerializeSnapshot(snapshot));
    }

    public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt)
    {
        if (gameData is null || _active is not { } run) return;
        var timeMs = Math.Max(0, (long)(_clock.UtcNow - run.StartedAt).TotalMilliseconds);
        run.Channel.Writer.TryWrite(new RecordedEvent(timeMs, RecordedEvent.SimHubKind, null, gameData));
        if (leaderboard is not null)
            run.Channel.Writer.TryWrite(new RecordedEvent(timeMs, RecordedEvent.SimHubLeaderboardKind, null, leaderboard));
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private void Enqueue(Run run, string kind, string? topic, string payload)
    {
        var timeMs = Math.Max(0, (long)(_clock.UtcNow - run.StartedAt).TotalMilliseconds);
        run.Channel.Writer.TryWrite(new RecordedEvent(timeMs, kind, topic, payload));
    }

    /// <summary>Never throws: any failure (write, flush or close) becomes <see cref="Fault"/> and ends the run.</summary>
    private async Task WriteAsync(Run run, Stream file)
    {
        try
        {
            await using (file.ConfigureAwait(false))
            await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
            await using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)) { NewLine = "\n" })
            {
                await foreach (var item in run.Channel.Reader.ReadAllAsync().ConfigureAwait(false))
                    await writer.WriteLineAsync(JsonSerializer.Serialize(item, RecordedEvent.Json)).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            Volatile.Write(ref _fault, e);
            lock (_gate)
            {
                if (ReferenceEquals(_active, run)) _active = null;
            }

            // Stops accepting events; whatever is still queued is dropped with the channel.
            run.Channel.Writer.TryComplete(e);
        }
    }
}
