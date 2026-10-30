using System.Net;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.Supervisor.Installation;
using PitChief.Supervisor.Updates;
using PitChief.Tests.Fakes;

namespace PitChief.Tests.Supervisor;

public sealed class UpdateInstallerTests : IDisposable
{
    private static readonly Version Old = new(4, 19, 4, 8);
    private static readonly Version New = new(4, 19, 5, 8);
    private static readonly LaunchRequest Acc = new("ACC", "Wyścig liga");
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "PitChiefTests", Guid.NewGuid().ToString("N"));
    private readonly FakeProcessHost _host = new();
    private readonly FakeCrewChiefSupervisor _supervisor = new();
    private readonly UpdateInfo _info = new(New, new Uri("https://example.test/CrewChiefV4-4.19.5.8.msi"), null, "Crew Chief", 203);
    private readonly CrewChiefInstall _install;
    private readonly byte[] _msi = new byte[200_000];
    private Version? _exeVersion = New;
    private StubHttpHandler _handler;

    public UpdateInstallerTests()
    {
        var folder = Path.Combine(_root, "CrewChief");
        _install = new CrewChiefInstall(folder, Old, new CrewChiefPaths(folder, Path.Combine(_root, "Documents")));
        _handler = new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Bytes(_msi)));
        _host.OnRunToExit = _ =>
        {
            _supervisor.Calls.Add("msiexec");
            return 0;
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string LogsFolder => Path.Combine(_root, "logs");

    private string DownloadFolder => Path.Combine(_root, "download");

    private UpdateInstaller Installer()
        => new(new HttpClient(_handler), _host, _supervisor, _ => _exeVersion, LogsFolder, DownloadFolder);

    private void SetRunning(SupervisorState state = SupervisorState.Running)
        => _supervisor.Status = new SupervisorStatus(state, Acc, null, []);

    [Fact]
    public async Task Install_runs_msiexec_with_passive_and_log_arguments()
    {
        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        var msiPath = Path.Combine(DownloadFolder, "CrewChiefV4-4.19.5.8.msi");
        var logPath = Path.Combine(LogsFolder, "msi-4.19.5.8.log");
        var call = Assert.Single(_host.RunToExitCalls);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), call.ExePath);
        Assert.Equal($"/i \"{msiPath}\" /passive /norestart /l*v \"{logPath}\"", call.Arguments);
        Assert.Equal(TimeSpan.FromMinutes(10), call.Timeout);
        Assert.Equal(_msi.Length, new FileInfo(msiPath).Length);
        Assert.Equal(UpdateOutcome.Installed, result.Outcome);
        Assert.Equal(logPath, result.MsiLogPath);
        Assert.Null(result.Message);
        Assert.Equal(["Stop", "msiexec"], _supervisor.Calls);
    }

    [Fact]
    public async Task Install_reports_download_progress_up_to_one()
    {
        var progress = new SyncProgress();

        await Installer().InstallAsync(_info, _install, progress, Ct);

        Assert.NotEmpty(progress.Values);
        Assert.Equal(1.0, progress.Values[^1]);
        Assert.All(progress.Values, v => Assert.InRange(v, 0.0, 1.0));
        Assert.Equal(progress.Values.Order(), progress.Values);
    }

    [Fact]
    public async Task Install_fails_when_msiexec_exit_code_is_non_zero()
    {
        _host.OnRunToExit = _ => 1603;

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Equal(Path.Combine(LogsFolder, "msi-4.19.5.8.log"), result.MsiLogPath);
        Assert.Equal("msiexec exit code 1603", result.Message);
    }

    [Fact]
    public async Task Install_succeeds_with_restart_message_on_exit_code_3010()
    {
        _host.OnRunToExit = _ => 3010;

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Installed, result.Outcome);
        Assert.Equal("Windows restart required to finish the update.", result.Message);
    }

    [Fact]
    public async Task Install_fails_when_exe_version_did_not_change()
    {
        _exeVersion = Old;

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Equal("Installed version did not change", result.Message);
        Assert.NotNull(result.MsiLogPath);
    }

    [Fact]
    public async Task Install_fails_when_exe_version_is_unreadable()
    {
        _exeVersion = null;

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task Install_fails_without_running_msiexec_when_download_fails()
    {
        _handler = new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Status(HttpStatusCode.NotFound)));

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Null(result.MsiLogPath);
        Assert.StartsWith("MSI download failed", result.Message);
        Assert.Empty(_host.RunToExitCalls);
        Assert.False(File.Exists(Path.Combine(DownloadFolder, "CrewChiefV4-4.19.5.8.msi")));
    }

    [Theory]
    [InlineData(SupervisorState.Running)]
    [InlineData(SupervisorState.Hung)]
    public async Task Install_restarts_CrewChief_only_if_it_was_running(SupervisorState state)
    {
        SetRunning(state);

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Installed, result.Outcome);
        Assert.Equal(["Stop", "msiexec", "Start"], _supervisor.Calls);
        Assert.Equal([Acc], _supervisor.StartRequests);
    }

    [Theory]
    [InlineData(SupervisorState.Stopped)]
    [InlineData(SupervisorState.Error)]
    public async Task Install_does_not_start_CrewChief_that_was_not_running(SupervisorState state)
    {
        _supervisor.Status = new SupervisorStatus(state, null, null, []);

        await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(["Stop", "msiexec"], _supervisor.Calls);
        Assert.Empty(_supervisor.StartRequests);
    }

    [Fact]
    public async Task Install_refuses_while_a_foreign_CrewChief_is_running()
    {
        _supervisor.Status = new SupervisorStatus(SupervisorState.ForeignRunning, null, "foreign", []);

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Null(result.MsiLogPath);
        Assert.Equal("CrewChief is running outside PitChief. Take over or close it before updating.", result.Message);
        Assert.Empty(_supervisor.Calls);
        Assert.Empty(_handler.Requests);
        Assert.Empty(_host.RunToExitCalls);
        Assert.False(Directory.Exists(DownloadFolder));
    }

    [Fact]
    public async Task Install_refuses_when_CrewChief_is_still_running_after_stop()
    {
        SetRunning();
        _host.Running = new FakeRunningProcess();

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Null(result.MsiLogPath);
        Assert.Equal("CrewChief is still running; the update was not installed.", result.Message);
        Assert.Empty(_handler.Requests);
        Assert.Empty(_host.RunToExitCalls);
        Assert.Equal(["Stop", "Start"], _supervisor.Calls);
        Assert.Equal([Acc], _supervisor.StartRequests);
    }

    [Fact]
    public async Task Install_restarts_CrewChief_after_failed_install_too()
    {
        SetRunning();
        _host.OnRunToExit = _ => 1603;

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Equal([Acc], _supervisor.StartRequests);
    }

    [Fact]
    public async Task Install_restarts_CrewChief_after_failed_download_too()
    {
        SetRunning();
        _handler = new StubHttpHandler((_, _) => Task.FromResult(StubHttpHandler.Status(HttpStatusCode.InternalServerError)));

        var result = await Installer().InstallAsync(_info, _install, null, Ct);

        Assert.Equal(UpdateOutcome.Failed, result.Outcome);
        Assert.Equal(["Stop", "Start"], _supervisor.Calls);
    }

    [Fact]
    public async Task Install_restarts_CrewChief_when_cancelled()
    {
        SetRunning();
        using var cts = new CancellationTokenSource();
        _host.OnRunToExit = _ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Installer().InstallAsync(_info, _install, null, cts.Token));

        Assert.Equal([Acc], _supervisor.StartRequests);
    }

    /// <summary>Reports synchronously, unlike <see cref="Progress{T}"/> which posts to the thread pool.</summary>
    private sealed class SyncProgress : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value) => Values.Add(value);
    }
}
