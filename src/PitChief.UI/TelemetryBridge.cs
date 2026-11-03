using System.Globalization;
using Microsoft.Extensions.Logging;
using PitChief.Bridge;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Core;
using PitChief.Core.Race;

namespace PitChief.UI;

/// <summary>Folders the diagnostics read from and write to.</summary>
/// <param name="LogsFolder">PitChief's own log files.</param>
/// <param name="RecordingsFolder">Where "record session" writes <c>.pcrec</c> files.</param>
public sealed record DiagnosticsFolders(string LogsFolder, string RecordingsFolder)
{
    public static DiagnosticsFolders Default { get; } = new(AppPaths.LogsFolder, AppPaths.RecordingsFolder);
}

/// <summary>
/// The telemetry bridge as the app uses it: one <see cref="BridgeService"/> for the whole run (SimHub data and the
/// CrewChief spotter's shared memory), started once before the supervisor exists, plus the diagnostics actions
/// (recording, replay). A start that fails is logged and reported in <see cref="StartError"/>; the app keeps running.
/// </summary>
public sealed class TelemetryBridge(
    BridgeService service,
    RadioLog radio,
    DiagnosticsFolders folders,
    IClock clock,
    ILogger<TelemetryBridge> logger) : IAsyncDisposable, IDisposable
{
    private readonly Lock _gate = new();
    private Task? _start;
    private volatile bool _started;
    private volatile string? _startError;
    private SessionRecorder? _lastRecorder;
    private string? _recordingPath;

    public BridgeService Service => service;

    public RadioLog Radio => radio;

    /// <summary>True once the bridge loops run.</summary>
    public bool IsStarted => _started;

    /// <summary>Why the bridge could not start; null when it started or was not started yet.</summary>
    public string? StartError => _startError;

    /// <summary>What SimHub can deliver now.</summary>
    public SimSourceState SimHubState => service.SourceState;

    /// <summary>How often SimHub's data changes (10 Hz on SimHub Free, 60 Hz licensed); null until known.</summary>
    public double? SimHubHz => service.SourceHz;

    public TimeSpan? SimHubLatency => service.SourceLatency;

    /// <summary>Old CrewChief MQTT events the last replay skipped.</summary>
    public int LastReplaySkippedLegacy { get; private set; }

    public bool IsRecording => service.Recorder is { IsRecording: true };

    /// <summary>The file of the current or latest recording; null before the first.</summary>
    public string? RecordingPath => Volatile.Read(ref _recordingPath);

    /// <summary>The error that stopped the current or latest recording; null when none.</summary>
    public Exception? RecordingFault => Volatile.Read(ref _lastRecorder)?.Fault;

    /// <summary>
    /// Starts the SimHub source and the bridge loops. Runs once; later calls return the same task. Never throws: a failure ends up in <see cref="StartError"/>.
    /// </summary>
    public Task StartAsync(CancellationToken ct)
    {
        lock (_gate) return _start ??= StartCoreAsync(ct);
    }

    /// <summary>Starts recording every bridge input to a new file in the recordings folder; returns its path.</summary>
    public async Task<string> StartRecordingAsync()
    {
        await StopRecordingAsync().ConfigureAwait(false);

        var stamp = clock.UtcNow.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(folders.RecordingsFolder, $"session-{stamp}.pcrec");
        var recorder = new SessionRecorder(clock);
        await recorder.StartAsync(path).ConfigureAwait(false);

        Volatile.Write(ref _lastRecorder, recorder);
        Volatile.Write(ref _recordingPath, path);
        service.Recorder = recorder;
        logger.LogInformation("Recording session to {Path}", path);
        return path;
    }

    /// <summary>Stops the current recording (if any) and detaches it from the bridge. Never throws for write failures.</summary>
    public async Task StopRecordingAsync()
    {
        if (service.Recorder is not { } recorder) return;

        service.Recorder = null;
        await recorder.StopAsync().ConfigureAwait(false);
        if (recorder.Fault is { } fault)
            logger.LogError(fault, "Session recording failed ({Path})", RecordingPath);
        else
            logger.LogInformation("Session recording saved to {Path}", RecordingPath);
    }

    /// <summary>True while a replay runs; CrewChief must not be started meanwhile (see <see cref="BridgeService.BeginReplay"/>).</summary>
    public bool IsReplaying => service.IsReplaying;

    /// <summary>Raised (on the replaying thread) when a replay begins or ends.</summary>
    public event Action? ReplayChanged;

    /// <summary>
    /// Replays a recording into the bridge, isolated from live input (<see cref="BridgeService.BeginReplay"/>); live
    /// input resumes when it ends, also on error or cancellation. Returns the number of events delivered.
    /// </summary>
    public async Task<int> ReplayAsync(string path, double speed, CancellationToken ct)
    {
        logger.LogInformation("Replaying {Path} at speed {Speed}", path, speed);
        var input = service.BeginReplay();
        RaiseReplayChanged();
        try
        {
            var replayer = new SessionReplayer(clock);
            var count = await replayer.ReplayAsync(path, input, speed, ct).ConfigureAwait(false);
            LastReplaySkippedLegacy = replayer.SkippedLegacy;
            logger.LogInformation("Replayed {Count} events from {Path} ({Skipped} old MQTT events skipped)", count, path, replayer.SkippedLegacy);
            return count;
        }
        finally
        {
            service.EndReplay();
            RaiseReplayChanged();
        }
    }

    private void RaiseReplayChanged()
    {
        var handlers = ReplayChanged;
        if (handlers is null) return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action>())
        {
            try
            {
                handler();
            }
            catch (Exception)
            {
                // One broken subscriber must not starve the others.
            }
        }
    }

    /// <summary>Synchronous disposal for containers that dispose synchronously; everything inside avoids the caller's context.</summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopRecordingAsync().ConfigureAwait(false);
        }
        finally
        {
            await service.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task StartCoreAsync(CancellationToken ct)
    {
        try
        {
            await service.StartAsync(ct).ConfigureAwait(false);
            _started = true;
            logger.LogInformation("Telemetry bridge started (SimHub + CrewChief spotter)");
        }
        catch (Exception e)
        {
            _startError = e.Message;
            logger.LogError(e, "Telemetry bridge failed to start; live data is unavailable");
        }
    }
}
