using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace PitChief.Voice;

public enum EngineState
{
    Missing,
    Installing,
    Ready,
    Failed,
}

/// <param name="Step">The step running or the one that failed.</param>
/// <param name="Fraction">0–1 over all steps.</param>
public sealed record InstallStatus(EngineState State, string? Step, double Fraction, string? Error);

public interface IDownloader
{
    Task DownloadAsync(Uri url, string file, IProgress<double> progress, CancellationToken ct);
}

public interface ICommandRunner
{
    /// <summary>Runs <paramref name="exe"/> without a window; every output line goes to <paramref name="output"/>. Returns the exit code.</summary>
    Task<int> RunAsync(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, Action<string> output, CancellationToken ct);
}

/// <summary>
/// Installs the voice engine (spec S4a2 §4.1) into <c>engineFolder</c>, only when asked: uv (pinned, SHA-256 checked),
/// Python 3.11, a virtual environment, the packages of <c>requirements.txt</c> with their hashes, the pinned model,
/// and a check that the engine runs on CUDA. Finished steps are remembered; a new install resumes at the first
/// unfinished one. Nothing happens without <see cref="RequiredFreeBytes"/> free on the disk.
/// </summary>
public sealed partial class VoiceEngineInstaller(
    string engineFolder,
    string resourcesFolder,
    IDownloader downloader,
    ICommandRunner runner,
    Func<string, long> freeBytes,
    Func<CancellationToken, Task<EngineHello>> hello,
    ILogger<VoiceEngineInstaller> logger)
{
    public const long RequiredFreeBytes = 10L << 30;
    public const string UvVersion = "0.13.7";
    public const string PytorchIndex = "https://download.pytorch.org/whl/cu124";
    public const string PypiIndex = "https://pypi.org/simple";
    public static readonly Uri UvUrl = new($"https://github.com/astral-sh/uv/releases/download/{UvVersion}/uv-x86_64-pc-windows-msvc.zip");
    public static readonly IReadOnlyList<string> Steps = ["uv", "python", "venv", "packages", "model", "check"];

    private InstallStatus? _status;

    /// <summary>The official checksum of the uv archive (its <c>.sha256</c> on the release page).</summary>
    public string UvSha256 { get; init; } = "0cdc5b38fe5a8168ed6a25814f5ba43c21d313dd3187314fccb37b7cec46e021";

    public event Action? Changed;

    public string EngineFolder => engineFolder;

    public InstallStatus Status => _status ??= File.Exists(InstalledFile)
        ? new InstallStatus(EngineState.Ready, null, 1, null)
        : new InstallStatus(EngineState.Missing, null, 0, null);

    private string InstalledFile => Path.Combine(engineFolder, "installed.json");

    private string StepsFile => Path.Combine(engineFolder, "install-steps.json");

    private string UvExe => Path.Combine(engineFolder, "uv", "uv.exe");

    private string VenvPython => Path.Combine(engineFolder, "venv", "Scripts", "python.exe");

    private Dictionary<string, string> UvEnvironment => new()
    {
        ["UV_PYTHON_INSTALL_DIR"] = Path.Combine(engineFolder, "python"),
        ["UV_CACHE_DIR"] = Path.Combine(engineFolder, "cache"),
        ["UV_NO_CONFIG"] = "1",
    };

    public async Task InstallAsync(CancellationToken ct)
    {
        if (Status.State == EngineState.Installing) return;
        if (freeBytes(engineFolder) < RequiredFreeBytes)
        {
            Set(new InstallStatus(EngineState.Failed, null, 0, $"Not enough free disk space: {RequiredFreeBytes >> 30} GB needed"));
            return;
        }

        Directory.CreateDirectory(engineFolder);
        var done = ReadSteps();
        if (done.Contains("venv") && VenvOnMinorLink())
        {
            // Made before 0.1.4 on uv's junction, which some Windows machines refuse to traverse: make it again.
            foreach (var step in Steps.SkipWhile(s => s != "venv")) done.Remove(step);
            WriteSteps(done);
        }

        var current = Steps[0];
        try
        {
            foreach (var step in Steps)
            {
                current = step;
                if (done.Contains(step)) continue;
                Set(new InstallStatus(EngineState.Installing, step, (double)Steps.ToList().IndexOf(step) / Steps.Count, null));
                await RunStepAsync(step, ct).ConfigureAwait(false);
                done.Add(step);
                WriteSteps(done);
            }

            File.WriteAllText(InstalledFile, JsonSerializer.Serialize(new
            {
                uv = UvVersion,
                python = "3.11",
                chatterbox = "0.1.7",
                model = "5bb1f6ee58e50c3b8d408bc82a6d3740c2db6e18",
                date = DateTimeOffset.UtcNow,
            }));
            Set(new InstallStatus(EngineState.Ready, null, 1, null));
        }
        catch (OperationCanceledException)
        {
            Set(new InstallStatus(EngineState.Failed, current, 0, "Cancelled"));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or HttpRequestException or InstallStepException or UnauthorizedAccessException or VoiceEngineFailedException)
        {
            logger.LogWarning(e, "Voice engine install failed at {Step}", current);
            Set(new InstallStatus(EngineState.Failed, current, 0, e.Message));
        }
    }

    public void Uninstall()
    {
        if (Directory.Exists(engineFolder)) Directory.Delete(engineFolder, recursive: true);
        Set(new InstallStatus(EngineState.Missing, null, 0, null));
    }

    private async Task RunStepAsync(string step, CancellationToken ct)
    {
        switch (step)
        {
            case "uv":
                var zip = Path.Combine(engineFolder, "downloads", "uv.zip");
                await downloader.DownloadAsync(UvUrl, zip, new Progress<double>(), ct).ConfigureAwait(false);
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)));
                if (!hash.Equals(UvSha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(zip);
                    throw new InstallStepException($"uv download has a wrong SHA-256 ({hash})");
                }

                ZipFile.ExtractToDirectory(zip, Path.Combine(engineFolder, "uv"), overwriteFiles: true);
                File.Delete(zip);
                break;
            case "python":
                // Only into the engine folder: no python3.11.exe in %USERPROFILE%\.local\bin, nothing in the registry.
                try
                {
                    await RunAsync(UvExe, ["python", "install", "3.11", "--no-bin", "--no-registry"], UvEnvironment, ct).ConfigureAwait(false);
                }
                catch (InstallStepException e) when (e.Message.Contains("minor version link", StringComparison.Ordinal) && UnpackedPython() is not null)
                {
                    // Python is unpacked; only uv's cpython-3.11 junction was refused (seen on a Windows VM: os error 448,
                    // "untrusted mount point"). The venv step uses the unpacked python.exe, so the junction is not needed.
                    logger.LogWarning("uv could not link Python 3.11, using {Python}: {Reason}", UnpackedPython(), e.Message);
                }

                break;
            case "venv":
                // uv points the venv at its cpython-3.11 junction when there is one; without it, at the real folder.
                RemoveMinorLinks();
                var venv = Path.Combine(engineFolder, "venv");
                if (Directory.Exists(venv)) Directory.Delete(venv, recursive: true);
                await RunAsync(UvExe, ["venv", "--python", UnpackedPython() ?? "3.11", Path.Combine(engineFolder, "venv")], UvEnvironment, ct).ConfigureAwait(false);
                break;
            case "packages":
                await RunAsync(UvExe,
                [
                    "pip", "install", "--python", VenvPython, "--require-hashes", "-r", Path.Combine(resourcesFolder, "requirements.txt"),
                    "--index-url", PytorchIndex, "--extra-index-url", PypiIndex, "--index-strategy", "unsafe-best-match",
                ], UvEnvironment, ct).ConfigureAwait(false);
                // The downloaded wheels (about 5 GB with PyTorch) are not needed once the venv has the packages.
                var cache = UvEnvironment["UV_CACHE_DIR"];
                if (Directory.Exists(cache)) Directory.Delete(cache, recursive: true);
                break;
            case "model":
                Directory.CreateDirectory(Path.Combine(engineFolder, "home"));
                await RunAsync(VenvPython, ["-I", Path.Combine(resourcesFolder, "voicegen.py"), "--download"],
                    ChatterboxEngine.EnvironmentFor(engineFolder), ct).ConfigureAwait(false);
                break;
            case "check":
                var answer = await hello(ct).ConfigureAwait(false);
                if (answer.Device != "cuda") throw new InstallStepException("The voice engine needs an NVIDIA graphics card (CUDA)");
                break;
        }
    }

    // uv's minor-version folders (cpython-3.11-windows-...) are junctions to the patch folder (cpython-3.11.18-...).
    [GeneratedRegex(@"^cpython-\d+\.\d+-")]
    private static partial Regex MinorLinkName();

    private bool VenvOnMinorLink()
    {
        var config = Path.Combine(engineFolder, "venv", "pyvenv.cfg");
        if (!File.Exists(config)) return false;
        var home = File.ReadLines(config).Select(l => l.Split('=', 2)).FirstOrDefault(p => p.Length == 2 && p[0].Trim() == "home")?[1].Trim();
        return home is not null && MinorLinkName().IsMatch(Path.GetFileName(home));
    }

    private void RemoveMinorLinks()
    {
        var root = Path.Combine(engineFolder, "python");
        if (!Directory.Exists(root)) return;
        foreach (var link in Directory.EnumerateDirectories(root).Where(d => MinorLinkName().IsMatch(Path.GetFileName(d))))
        {
            try
            {
                Directory.Delete(link);   // not recursive: a junction goes, the folder it points at stays
            }
            catch (IOException e)
            {
                logger.LogWarning("Could not remove {Link}: {Reason}", link, e.Message);
            }
        }
    }

    /// <summary>python.exe of the newest Python 3.11 uv unpacked into the engine folder (never through a junction), or null.</summary>
    private string? UnpackedPython()
    {
        var root = Path.Combine(engineFolder, "python");
        if (!Directory.Exists(root)) return null;
        return Directory.EnumerateDirectories(root, "cpython-3.11.*-windows-*")
            .Select(d => new DirectoryInfo(d))
            .Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint) && File.Exists(Path.Combine(d.FullName, "python.exe"))
                        && Version.TryParse(d.Name.Split('-')[1], out _))
            .OrderByDescending(d => Version.Parse(d.Name.Split('-')[1]))
            .Select(d => Path.Combine(d.FullName, "python.exe"))
            .FirstOrDefault();
    }

    private async Task RunAsync(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, CancellationToken ct)
    {
        var tail = new Queue<string>();
        var code = await runner.RunAsync(exe, args, environment, line =>
        {
            logger.LogDebug("install: {Line}", line);
            lock (tail)
            {
                tail.Enqueue(line);
                if (tail.Count > 5) tail.Dequeue();
            }
        }, ct).ConfigureAwait(false);
        if (code != 0) throw new InstallStepException($"{Path.GetFileName(exe)} exited with {code}: {string.Join(" | ", tail)}");
    }

    private HashSet<string> ReadSteps()
    {
        try
        {
            return File.Exists(StepsFile) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(StepsFile)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void WriteSteps(HashSet<string> done) => File.WriteAllText(StepsFile, JsonSerializer.Serialize(done));

    private void Set(InstallStatus status)
    {
        _status = status;
        Changed?.Invoke();
    }

    private sealed class InstallStepException(string message) : Exception(message);
}

/// <summary>Downloads with the app's HttpClient, reporting progress when the length is known.</summary>
public sealed class HttpDownloader(HttpClient http) : IDownloader
{
    public async Task DownloadAsync(Uri url, string file, IProgress<double> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(progress);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var length = response.Content.Headers.ContentLength;
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = File.Create(file);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            total += read;
            if (length is > 0) progress.Report((double)total / length.Value);
        }
    }
}

/// <summary>Runs a command without a window, UTF-8 output line by line.</summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    public async Task<int> RunAsync(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, Action<string> output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(output);
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        foreach (var (key, value) in environment) info.Environment[key] = value;
        using var process = Process.Start(info) ?? throw new IOException($"{exe} did not start");
        process.OutputDataReceived += (_, e) => { if (e.Data is { } line) output(line); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is { } line) output(line); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return process.ExitCode;
    }
}
