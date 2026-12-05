using System.IO.Compression;
using System.Security.Cryptography;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>Installing the voice engine, with fake downloads and fake commands (nothing is downloaded or run).</summary>
public sealed class VoiceEngineInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-installer-" + Guid.NewGuid().ToString("N"));
    private readonly string _engine;
    private readonly string _resources;
    private readonly FakeDownloader _downloads = new();
    private readonly FakeRunner _runner = new();
    private readonly LogSink<VoiceEngineInstaller> _log = new();
    private long _free = 50L << 30;
    private string _device = "cuda";

    public VoiceEngineInstallerTests()
    {
        _engine = Path.Combine(_root, "voicegen");
        _resources = Path.Combine(_root, "app", "voicegen");
        Directory.CreateDirectory(_resources);
        File.WriteAllText(Path.Combine(_resources, "requirements.txt"), "chatterbox-tts==0.1.7 --hash=sha256:x\n");
        File.WriteAllText(Path.Combine(_resources, "voicegen.py"), "# fake\n");
        _downloads.Content = UvZip();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static byte[] UvZip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("uv.exe").Open());
            w.Write("fake uv");
        }

        return ms.ToArray();
    }

    private VoiceEngineInstaller Installer(string? uvSha256 = null) => new(_engine, _resources, _downloads, _runner, _ => _free, _ => Task.FromResult(new EngineHello(_device, 10)), _log)
    {
        UvSha256 = uvSha256 ?? Convert.ToHexString(SHA256.HashData(_downloads.Content)),
    };

    [Fact]
    public async Task Steps_run_in_order_and_end_ready()
    {
        var installer = Installer();

        await installer.InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Ready, installer.Status.State);
        // The uv step only downloads and unpacks; every other step is a command.
        Assert.Equal(["python", "venv", "packages", "model"], _runner.Calls.Select(c => c.Step));
        Assert.True(File.Exists(Path.Combine(_engine, "installed.json")));
        Assert.True(File.Exists(Path.Combine(_engine, "uv", "uv.exe")));
        Assert.Equal(new Uri("https://github.com/astral-sh/uv/releases/download/0.13.7/uv-x86_64-pc-windows-msvc.zip"), _downloads.Urls.Single());
        Assert.Equal(EngineState.Ready, Installer().Status.State);
    }

    [Fact]
    public async Task A_wrong_uv_hash_fails_without_unpacking()
    {
        var installer = Installer(uvSha256: "00");

        await installer.InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Failed, installer.Status.State);
        Assert.Contains("SHA-256", installer.Status.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_engine, "uv", "uv.exe")));
        Assert.Empty(_runner.Calls);
    }

    [Fact]
    public async Task An_interrupted_install_resumes_at_the_first_unfinished_step()
    {
        _runner.FailOn = "packages";
        var first = Installer();
        await first.InstallAsync(CancellationToken.None);
        Assert.Equal(EngineState.Failed, first.Status.State);
        Assert.Contains("packages", first.Status.Step, StringComparison.Ordinal);

        _runner.FailOn = null;
        _runner.Calls.Clear();
        _downloads.Urls.Clear();
        var second = Installer();
        await second.InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Ready, second.Status.State);
        Assert.Equal(["packages", "model"], _runner.Calls.Select(c => c.Step));
        Assert.Empty(_downloads.Urls);
    }

    [Fact]
    public async Task Not_enough_disk_space_stops_before_any_download()
    {
        _free = 9L << 30;
        var installer = Installer();

        await installer.InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Failed, installer.Status.State);
        Assert.Empty(_downloads.Urls);
        Assert.Empty(_runner.Calls);
    }

    [Fact]
    public async Task No_cuda_marks_the_install_failed_not_ready()
    {
        _device = "cpu";
        var installer = Installer();

        await installer.InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Failed, installer.Status.State);
        Assert.Contains("NVIDIA", installer.Status.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_engine, "installed.json")));
    }

    [Fact]
    public async Task Packages_are_installed_with_hashes_and_the_cache_in_the_engine_folder()
    {
        await Installer().InstallAsync(CancellationToken.None);

        var packages = _runner.Calls.Single(c => c.Step == "packages");
        Assert.Equal(Path.Combine(_engine, "uv", "uv.exe"), packages.Exe);
        Assert.Contains("--require-hashes", packages.Args);
        Assert.Contains(Path.Combine(_resources, "requirements.txt"), packages.Args);
        Assert.Contains("https://download.pytorch.org/whl/cu124", packages.Args);
        Assert.Equal(Path.Combine(_engine, "cache"), packages.Environment["UV_CACHE_DIR"]);
        var model = _runner.Calls.Single(c => c.Step == "model");
        Assert.Equal(Path.Combine(_engine, "venv", "Scripts", "python.exe"), model.Exe);
        Assert.Equal(["-I", Path.Combine(_resources, "voicegen.py"), "--download"], model.Args);
        Assert.Equal(Path.Combine(_engine, "hf"), model.Environment["HF_HOME"]);
    }

    // What uv 0.13.7 printed on a Windows VM: Python was unpacked, then the 3.11 junction was refused (os error 448).
    private int? MinorLinkRefused(string step, Action<string> output, bool unpacked)
    {
        if (step != "python") return null;
        if (unpacked)
        {
            var folder = Path.Combine(_engine, "python", "cpython-3.11.18-windows-x86_64-none");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "python.exe"), "fake");
        }

        output("Downloaded cpython-3.11.18-windows-x86_64-none (download)");
        output("error: Failed to create Python minor version link directory");
        output("  Caused by: The path cannot be traversed because it contains an untrusted mount point. (os error 448)");
        return 2;
    }

    [Fact]
    public async Task A_refused_minor_version_link_is_not_fatal_and_the_venv_uses_the_unpacked_python()
    {
        _runner.Answer = (step, output) => MinorLinkRefused(step, output, unpacked: true);
        var installer = Installer();

        await installer.InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Ready, installer.Status.State);
        var venv = _runner.Calls.Single(c => c.Step == "venv");
        Assert.Equal(["venv", "--python", Path.Combine(_engine, "python", "cpython-3.11.18-windows-x86_64-none", "python.exe"), Path.Combine(_engine, "venv")], venv.Args);
    }

    [Fact]
    public async Task A_refused_minor_version_link_without_an_unpacked_python_still_fails()
    {
        _runner.Answer = (step, output) => MinorLinkRefused(step, output, unpacked: false);
        var installer = Installer();

        await installer.InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Failed, installer.Status.State);
        Assert.DoesNotContain(_runner.Calls, c => c.Step == "venv");
    }

    private string MinorLink => Path.Combine(_engine, "python", "cpython-3.11-windows-x86_64-none");

    private string Unpacked => Path.Combine(_engine, "python", "cpython-3.11.18-windows-x86_64-none");

    // uv's junction stands in as an empty folder (a test cannot make a junction without rights).
    private void UnpackedPythonWithMinorLink()
    {
        Directory.CreateDirectory(Unpacked);
        File.WriteAllText(Path.Combine(Unpacked, "python.exe"), "fake");
        Directory.CreateDirectory(MinorLink);
    }

    [Fact]
    public async Task The_minor_version_link_is_removed_before_the_venv_so_it_points_at_the_real_folder()
    {
        // VM: venv\pyvenv.cfg said home = ...\cpython-3.11-windows-x86_64-none (the junction), and Windows refused
        // to traverse it (os error 448) when the packages step asked the venv's python.exe.
        var linkAtVenv = true;
        _runner.Answer = (step, _) =>
        {
            if (step == "python") UnpackedPythonWithMinorLink();
            if (step == "venv") linkAtVenv = Directory.Exists(MinorLink);
            return null;
        };

        await Installer().InstallAsync(CancellationToken.None);

        Assert.False(linkAtVenv);
        Assert.True(File.Exists(Path.Combine(Unpacked, "python.exe")));
    }

    [Fact]
    public async Task A_venv_made_on_the_minor_version_link_is_made_again()
    {
        UnpackedPythonWithMinorLink();
        Directory.CreateDirectory(Path.Combine(_engine, "venv"));
        File.WriteAllText(Path.Combine(_engine, "venv", "pyvenv.cfg"), $"home = {MinorLink}\nversion_info = 3.11\n");
        File.WriteAllText(Path.Combine(_engine, "install-steps.json"), """["uv","python","venv"]""");

        await Installer().InstallAsync(CancellationToken.None);

        Assert.Equal(["venv", "packages", "model"], _runner.Calls.Select(c => c.Step));
        Assert.False(Directory.Exists(MinorLink));
    }

    [Fact]
    public async Task Python_is_installed_only_into_the_engine_folder()
    {
        await Installer().InstallAsync(CancellationToken.None);

        // Without these uv also writes python3.11.exe to %USERPROFILE%\.local\bin and registers Python in the registry.
        var python = _runner.Calls.Single(c => c.Step == "python");
        Assert.Equal(["python", "install", "3.11", "--no-bin", "--no-registry"], python.Args);
        Assert.Equal(Path.Combine(_engine, "python"), python.Environment["UV_PYTHON_INSTALL_DIR"]);
    }

    [Fact]
    public async Task The_package_cache_is_removed_once_the_packages_are_in()
    {
        // uv keeps every wheel it downloaded (about 5 GB with PyTorch); the venv does not need them.
        var cache = Path.Combine(_engine, "cache");
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache, "torch.whl"), "x");

        await Installer().InstallAsync(CancellationToken.None);

        Assert.Equal(EngineState.Ready, Installer().Status.State);
        Assert.False(Directory.Exists(cache));
    }

    [Fact]
    public void An_existing_installed_json_means_ready()
    {
        Directory.CreateDirectory(_engine);
        File.WriteAllText(Path.Combine(_engine, "installed.json"), "{}");

        Assert.Equal(EngineState.Ready, Installer().Status.State);
        Assert.Equal(EngineState.Missing, new VoiceEngineInstaller(Path.Combine(_root, "other"), _resources, _downloads, _runner, _ => _free, _ => Task.FromResult(new EngineHello("cuda", 10)), _log).Status.State);
    }

    [Fact]
    public async Task Uninstall_removes_the_engine_folder_and_keeps_voices()
    {
        var voices = Path.Combine(_root, "voices");
        Directory.CreateDirectory(voices);
        var installer = Installer();
        await installer.InstallAsync(CancellationToken.None);

        installer.Uninstall();

        Assert.False(Directory.Exists(_engine));
        Assert.True(Directory.Exists(voices));
        Assert.Equal(EngineState.Missing, installer.Status.State);
    }

    private sealed class FakeDownloader : IDownloader
    {
        public byte[] Content { get; set; } = [];

        public List<Uri> Urls { get; } = [];

        public Task DownloadAsync(Uri url, string file, IProgress<double> progress, CancellationToken ct)
        {
            Urls.Add(url);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, Content);
            progress.Report(1);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public List<(string Step, string Exe, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string> Environment)> Calls { get; } = [];

        public string? FailOn { get; set; }

        /// <summary>Answers a step itself (its output and exit code); null: the default answer.</summary>
        public Func<string, Action<string>, int?>? Answer { get; set; }

        public Task<int> RunAsync(string exe, IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment, Action<string> output, CancellationToken ct)
        {
            var step = args.Contains("--download") ? "model"
                : args.Count > 0 && args[0] == "python" ? "python"
                : args.Count > 0 && args[0] == "venv" ? "venv"
                : args.Count > 1 && args[0] == "pip" ? "packages"
                : "uv";
            Calls.Add((step, exe, args, environment));
            output("working on " + step);
            return Task.FromResult(Answer?.Invoke(step, output) ?? (step == FailOn ? 1 : 0));
        }
    }
}
