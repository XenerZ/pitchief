using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace PitChief.Voice;

/// <summary>A running helper process spoken to one line at a time (UTF-8 stdin/stdout).</summary>
public interface IVoiceProcess : IDisposable
{
    Task WriteLineAsync(string line, CancellationToken ct);

    /// <summary>The next line, or null when the process has exited.</summary>
    Task<string?> ReadLineAsync(CancellationToken ct);

    bool HasExited { get; }

    /// <summary>The last lines the process wrote to stderr (why it died), joined; empty when none.</summary>
    string Errors { get; }

    void Kill();
}

public interface IVoiceProcessFactory
{
    IVoiceProcess Start(string python, string script, IReadOnlyDictionary<string, string> environment);
}

/// <summary>Starts <c>python script</c> without a window; stderr goes to the log (the engine's own messages).</summary>
public sealed class WindowsVoiceProcessFactory(ILogger<WindowsVoiceProcessFactory> logger) : IVoiceProcessFactory
{
    public IVoiceProcess Start(string python, string script, IReadOnlyDictionary<string, string> environment)
    {
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
            WorkingDirectory = Path.GetDirectoryName(script) ?? Environment.CurrentDirectory,
        };
        info.ArgumentList.Add("-I");
        info.ArgumentList.Add(script);
        foreach (var (key, value) in environment) info.Environment[key] = value;

        var process = Process.Start(info) ?? throw new VoiceEngineFailedException("The voice engine did not start.");
        var running = new Running(process);
        process.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            running.Remember(e.Data);
            if (e.Data.Contains("Error", StringComparison.Ordinal) || e.Data.Contains("Traceback", StringComparison.Ordinal))
                logger.LogWarning("voicegen: {Line}", e.Data);
            else
                logger.LogDebug("voicegen: {Line}", e.Data);
        };
        process.BeginErrorReadLine();
        return running;
    }

    private sealed class Running(Process process) : IVoiceProcess
    {
        private const int ErrorLines = 6;
        private readonly Queue<string> _errors = new();

        public bool HasExited => process.HasExited;

        public string Errors
        {
            get
            {
                lock (_errors) return string.Join(" | ", _errors);
            }
        }

        public void Remember(string line)
        {
            lock (_errors)
            {
                _errors.Enqueue(line.Trim());
                if (_errors.Count > ErrorLines) _errors.Dequeue();
            }
        }

        public async Task WriteLineAsync(string line, CancellationToken ct)
        {
            await process.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        }

        public async Task<string?> ReadLineAsync(CancellationToken ct) => await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);

        public void Kill()
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                // Only the wait without a time limit reads stderr to its end (the lines saying why it died).
                Task.Run(process.WaitForExit).Wait(TimeSpan.FromSeconds(2));
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }

        public void Dispose() => process.Dispose();
    }
}
