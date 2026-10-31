using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using PitChief.Bridge.Mqtt;
using PitChief.Bridge.SharedMemory;
using PitChief.Core;

namespace PitChief.Bridge.Recording;

/// <summary>
/// Records every bridge input to a <c>.pcrec</c> file (GZip of JSON Lines, one <see cref="RecordedEvent"/> per line).
/// Inputs only enqueue onto the recorder's own channel; a writer task does the I/O, so the broker's hot path never blocks.
/// </summary>
/// <remarks>
/// Default folder: <see cref="AppPaths.RecordingsFolder"/>. This is a long-lived streaming gzip file, so it deliberately
/// does not go through <c>AtomicFile</c> (a temp-file swap makes no sense for an append stream).
/// </remarks>
public sealed class SessionRecorder(IClock clock) : IBridgeInput, IAsyncDisposable
{
    private readonly object _gate = new();
    private Channel<RecordedEvent>? _channel;
    private Task? _writer;
    private DateTimeOffset _startedAt;

    public bool IsRecording
    {
        get { lock (_gate) return _channel is not null; }
    }

    public Task StartAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        lock (_gate)
        {
            if (_channel is not null)
                throw new InvalidOperationException("A recording is already in progress.");

            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            var channel = Channel.CreateUnbounded<RecordedEvent>(
                new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
            _startedAt = clock.UtcNow;
            _channel = channel;
            _writer = Task.Run(() => WriteAsync(stream, channel.Reader));
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        Channel<RecordedEvent>? channel;
        Task? writer;
        lock (_gate)
        {
            channel = _channel;
            writer = _writer;
            _channel = null;
            _writer = null;
        }

        if (channel is null || writer is null) return;
        channel.Writer.TryComplete();
        await writer.ConfigureAwait(false);
    }

    public void OnMqtt(MqttInbound inbound)
    {
        if (inbound is null || !IsRecording) return;
        Enqueue(RecordedEvent.MqttKind, inbound.Topic, Encoding.UTF8.GetString(inbound.Payload.Span));
    }

    public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot)
    {
        if (!IsRecording) return;
        Enqueue(RecordedEvent.SharedMemoryKind, null, RecordedEvent.SerializeSnapshot(snapshot));
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private void Enqueue(string kind, string? topic, string payload)
    {
        Channel<RecordedEvent>? channel;
        DateTimeOffset startedAt;
        lock (_gate)
        {
            channel = _channel;
            startedAt = _startedAt;
        }

        if (channel is null) return;
        var timeMs = Math.Max(0, (long)(clock.UtcNow - startedAt).TotalMilliseconds);
        channel.Writer.TryWrite(new RecordedEvent(timeMs, kind, topic, payload));
    }

    private static async Task WriteAsync(FileStream file, ChannelReader<RecordedEvent> reader)
    {
        await using (file.ConfigureAwait(false))
        await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
        await using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            try
            {
                await foreach (var item in reader.ReadAllAsync().ConfigureAwait(false))
                    await writer.WriteLineAsync(JsonSerializer.Serialize(item, RecordedEvent.Json)).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // Disk problem: stop recording quietly; the bridge keeps running.
            }
        }
    }
}
