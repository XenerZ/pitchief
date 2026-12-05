using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace PitChief.Voice;

public sealed record EngineHello(string Device, double VramTotalGb);

/// <summary>One generated phrase: <paramref name="Seconds"/> of raw (untrimmed) audio, or the engine's error.</summary>
public sealed record SayResult(bool Ok, double Seconds, string? Error);

/// <summary>The engine cannot be kept running (it crashed or hung <see cref="ChatterboxEngine.MaxRestarts"/> times in a row).</summary>
public sealed class VoiceEngineFailedException(string message) : Exception(message);

/// <summary>The voice sample was refused (too short or long, unreadable).</summary>
public sealed class VoiceSampleException(string message) : Exception(message);

/// <summary>Generates speech: load a voice sample once, then say phrases into WAV files.</summary>
public interface IVoiceEngine : IAsyncDisposable
{
    Task<EngineHello> StartAsync(CancellationToken ct);

    /// <summary>Loads the voice to clone; returns the sample's length in seconds.</summary>
    /// <exception cref="VoiceSampleException">The sample is refused.</exception>
    Task<double> LoadVoiceAsync(string sampleFile, CancellationToken ct);

    /// <summary>Says <paramref name="text"/> at <paramref name="speed"/> (1 = as generated) with Chatterbox's <paramref name="expression"/>.</summary>
    /// <exception cref="VoiceEngineFailedException">The engine failed <see cref="ChatterboxEngine.MaxRestarts"/> times in a row.</exception>
    Task<SayResult> SayAsync(string text, string language, string outFile, double speed, double expression, CancellationToken ct);
}

/// <summary>
/// Chatterbox Multilingual in the voicegen.py helper process (one JSON command per line, spec S4a2 §4.2). A crashed
/// process or one that does not answer within <see cref="AnswerTimeout"/> is restarted (and given the voice again);
/// after <see cref="MaxRestarts"/> restarts in a row the engine fails. Its files stay in the engine folder.
/// </summary>
public sealed class ChatterboxEngine(IVoiceProcessFactory factory, string engineFolder, ILogger<ChatterboxEngine> logger, TimeProvider time) : IVoiceEngine
{
    public const int MaxRestarts = 3;
    public const double Temperature = 0.5;
    public const double Cfg = 0.3;
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(120);

    private IVoiceProcess? _process;
    private long _nextId;
    private string? _sample;

    public string ScriptPath { get; init; } = Path.Combine(AppContext.BaseDirectory, "voicegen", "voicegen.py");

    /// <summary>Waits for the answer time limit; tests replace it.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = (span, ct) => Task.Delay(span, time, ct);

    public string PythonPath => Path.Combine(engineFolder, "venv", "Scripts", "python.exe");

    public IReadOnlyDictionary<string, string> Environment => EnvironmentFor(engineFolder);

    /// <summary>The engine's environment: its files (model, caches, <c>.pkuseg</c>) stay in <paramref name="engineFolder"/>.</summary>
    public static IReadOnlyDictionary<string, string> EnvironmentFor(string engineFolder) => new Dictionary<string, string>
    {
        ["HF_HOME"] = Path.Combine(engineFolder, "hf"),
        ["HOME"] = Path.Combine(engineFolder, "home"),
        ["USERPROFILE"] = Path.Combine(engineFolder, "home"),
        ["PYTHONUTF8"] = "1",
        ["PYTHONIOENCODING"] = "utf-8",
        ["TQDM_DISABLE"] = "1",
        ["TRANSFORMERS_VERBOSITY"] = "error",
    };

    public async Task<EngineHello> StartAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(Path.Combine(engineFolder, "home"));
        var process = _process = factory.Start(PythonPath, ScriptPath, Environment);
        var reply = await AskAsync(new JsonObject { ["cmd"] = "hello" }, ct).ConfigureAwait(false)
            ?? throw new VoiceEngineFailedException(("The voice engine did not answer. " + process.Errors).TrimEnd());
        return new EngineHello((string?)reply["device"] ?? "?", (double?)reply["vram_total_gb"] ?? 0);
    }

    public async Task<double> LoadVoiceAsync(string sampleFile, CancellationToken ct)
    {
        for (var restarts = 0; ; restarts++)
        {
            if (await AskAsync(new JsonObject { ["cmd"] = "voice", ["sample"] = sampleFile }, ct).ConfigureAwait(false) is { } reply)
            {
                if ((bool?)reply["ok"] != true) throw new VoiceSampleException((string?)reply["error"] ?? "The sample was refused.");
                _sample = sampleFile;
                return (double?)reply["seconds"] ?? 0;
            }

            if (restarts == MaxRestarts) throw new VoiceEngineFailedException($"The voice engine failed {MaxRestarts} times in a row.");
            logger.LogWarning("Voice engine crashed or did not answer while loading a voice; restarting");
            await RestartAsync(ct).ConfigureAwait(false);
        }
    }

    public async Task<SayResult> SayAsync(string text, string language, string outFile, double speed, double expression, CancellationToken ct)
    {
        var command = new JsonObject
        {
            ["cmd"] = "say",
            ["text"] = text,
            ["lang"] = language,
            ["out"] = outFile,
            ["temperature"] = Temperature,
            ["cfg"] = Cfg,
            ["speed"] = speed,
            ["exaggeration"] = expression,
        };
        for (var restarts = 0; ; restarts++)
        {
            if (await AskAsync(command.DeepClone().AsObject(), ct).ConfigureAwait(false) is { } reply)
            {
                return (bool?)reply["ok"] == true
                    ? new SayResult(true, (double?)reply["seconds"] ?? 0, null)
                    : new SayResult(false, 0, (string?)reply["error"] ?? "unknown error");
            }

            if (restarts == MaxRestarts) throw new VoiceEngineFailedException($"The voice engine failed {MaxRestarts} times in a row.");
            logger.LogWarning("Voice engine crashed or did not answer in {Seconds} s; restarting", AnswerTimeout.TotalSeconds);
            await RestartAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task RestartAsync(CancellationToken ct)
    {
        Stop();
        _process = factory.Start(PythonPath, ScriptPath, Environment);
        await AskAsync(new JsonObject { ["cmd"] = "hello" }, ct).ConfigureAwait(false);
        if (_sample is { } sample) await AskAsync(new JsonObject { ["cmd"] = "voice", ["sample"] = sample }, ct).ConfigureAwait(false);
    }

    // The answer to one command: the output line carrying its id. Anything else on stdout (a library's own print, a late
    // answer to an earlier command) is skipped. Null when the process is gone or silent for AnswerTimeout. Without an
    // answer (null, cancellation, an error) the process is stopped: a read may still be waiting on its output, and the
    // next command must not get this one's answer — it starts a fresh process instead.
    private async Task<JsonObject?> AskAsync(JsonObject command, CancellationToken ct)
    {
        if (_process is not { HasExited: false } process) return null;
        var id = ++_nextId;
        command["id"] = id;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var answered = false;
        try
        {
            await process.WriteLineAsync(command.ToJsonString(), ct).ConfigureAwait(false);
            var limit = Wait(AnswerTimeout, stop.Token);
            while (true)
            {
                var read = process.ReadLineAsync(stop.Token);
                var first = await Task.WhenAny(read, limit).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (first != read || await read.ConfigureAwait(false) is not { } line) return null;
                if (Parse(line) is { } reply && (long?)reply["id"] == id)
                {
                    answered = true;
                    return reply;
                }

                logger.LogDebug("Voice engine output skipped: {Line}", line);
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            logger.LogWarning("Voice engine answer unreadable: {Reason}", e.Message);
            return null;
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            if (!answered) Stop();
        }
    }

    private static JsonObject? Parse(string line)
    {
        if (!line.StartsWith('{')) return null;
        try
        {
            return JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void Stop()
    {
        if (_process is null) return;
        _process.Kill();
        _process.Dispose();
        _process = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_process is { HasExited: false } process)
        {
            try
            {
                await process.WriteLineAsync(new JsonObject { ["cmd"] = "quit" }.ToJsonString(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // Already gone.
            }
        }

        Stop();
    }
}
