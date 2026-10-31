using PitChief.Supervisor.Processes;

namespace PitChief.Tests.Supervisor;

/// <remarks>
/// Tests here create real windows in the test process; xUnit runs one class's tests sequentially, so
/// <see cref="Test_process_without_windows_is_healthy"/> never sees another test's window.
/// </remarks>
[Collection(PitChief.Tests.UI.UiCollection.Name)]
public class WindowResponsivenessTests
{
    private const string FatalStartupTitle = "Fatal error during start up";

    [Fact]
    public void Test_process_without_windows_is_healthy()
        => Assert.Equal(default, WindowResponsiveness.Check(Environment.ProcessId));

    [Fact]
    public void Unknown_process_id_is_healthy()
        => Assert.Equal(default, WindowResponsiveness.Check(int.MaxValue));

    [Fact]
    public async Task Windowless_process_and_exited_process_are_healthy()
    {
        var ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
        var process = new WindowsProcessHost().Start(ping, "-n 30 127.0.0.1");
        try
        {
            Assert.Equal(default, process.CheckWindows());
        }
        finally
        {
            process.Kill();
        }

        Assert.True(await process.WaitForExitAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.Equal(default, process.CheckWindows());
    }

    [Fact]
    public void Hidden_fatal_startup_dialog_is_reported_until_it_is_destroyed_and_is_not_unresponsive()
    {
        using (TestWindow.Create(FatalStartupTitle, visible: false))
        {
            Assert.Equal(
                new WindowHealth(FatalDialog: true, Unresponsive: false),
                WindowResponsiveness.Check(Environment.ProcessId));
        }

        Assert.Equal(default, WindowResponsiveness.Check(Environment.ProcessId));
    }

    [Theory]
    [InlineData("fatal error during start up")]
    [InlineData("Fatal error during start up - details")]
    [InlineData("Crew Chief V4")]
    public void Responsive_window_with_other_title_is_healthy(string title)
    {
        using var window = TestWindow.Create(title, visible: false);

        Assert.Equal(default, WindowResponsiveness.Check(Environment.ProcessId));
    }

    [Fact]
    public void Responsive_visible_window_is_not_unresponsive()
    {
        using var window = TestWindow.Create("Crew Chief V4", visible: true);

        Assert.False(WindowResponsiveness.Check(Environment.ProcessId).Unresponsive);
    }

    [Fact]
    public void Window_whose_thread_stopped_pumping_is_unresponsive_but_not_a_fatal_dialog()
    {
        using var release = new ManualResetEventSlim();
        using var window = TestWindow.Create("Crew Chief V4", visible: false);
        try
        {
            window.Hang(release);

            Assert.Equal(
                new WindowHealth(FatalDialog: false, Unresponsive: true),
                WindowResponsiveness.Check(Environment.ProcessId));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public void HideWindows_hides_every_visible_window_and_reports_the_main_one()
    {
        using var main = TestWindow.Create("Crew Chief V4.18", visible: true);
        using var other = TestWindow.Create("Other", visible: true);

        Assert.Equal(new WindowHideResult(AnyHidden: true, MainWindowHidden: true), ProcessWindows.HideWindows(Environment.ProcessId));

        Assert.True(main.WaitUntilVisible(false));
        Assert.True(other.WaitUntilVisible(false));
        // Nothing visible is left; a main window this call did not hide does not count (R21).
        Assert.Equal(default, ProcessWindows.HideWindows(Environment.ProcessId));
    }

    [Fact]
    public void HideWindows_does_not_count_a_main_window_that_is_not_visible_yet()
    {
        // WinForms creates the titled main window invisible and shows it only after Load.
        using var main = TestWindow.Create("Crew Chief V4.18", visible: false);

        Assert.Equal(default, ProcessWindows.HideWindows(Environment.ProcessId));
    }

    [Fact]
    public void HideWindows_of_a_splash_alone_does_not_report_the_main_window_hidden()
    {
        using var splash = TestWindow.Create("", visible: true);

        Assert.Equal(new WindowHideResult(AnyHidden: true, MainWindowHidden: false), ProcessWindows.HideWindows(Environment.ProcessId));
        Assert.True(splash.WaitUntilVisible(false));
    }

    [Fact]
    public void HideWindows_without_windows_hides_nothing()
        => Assert.Equal(default, ProcessWindows.HideWindows(int.MaxValue));

    [Fact]
    public void ShowMainWindow_shows_the_hidden_crew_chief_window_only()
    {
        using var other = TestWindow.Create("Other", visible: false);
        using var main = TestWindow.Create("Crew Chief V4.18", visible: false);

        Assert.True(ProcessWindows.ShowMainWindow(Environment.ProcessId));

        Assert.True(main.WaitUntilVisible(true));
        Assert.False(other.IsVisible);
    }

    [Fact]
    public void ShowMainWindow_without_windows_returns_false()
        => Assert.False(ProcessWindows.ShowMainWindow(int.MaxValue));

    [Fact]
    public void Main_window_is_the_crew_chief_titled_one_else_the_first_titled_one()
    {
        Assert.Equal(3, ProcessWindows.SelectMainWindow([(1, ""), (2, "GDI+ Window"), (3, "Crew Chief V4.18")]));
        Assert.Equal(2, ProcessWindows.SelectMainWindow([(1, ""), (2, "GDI+ Window"), (3, "Other")]));
        Assert.Equal(0, ProcessWindows.SelectMainWindow([(1, ""), (2, "")]));
        Assert.Equal(0, ProcessWindows.SelectMainWindow([]));
    }
}

public class WindowResponsivenessProbeOrderTests
{
    [Fact]
    public void Probing_stops_at_the_first_hung_window()
    {
        var probed = new List<nint>();
        var health = WindowResponsiveness.Check(
            [1, 2, 3],
            hWnd =>
            {
                probed.Add(hWnd);
                return true;
            },
            _ => throw new InvalidOperationException("A hung window's title must not be read."));

        Assert.Equal(new WindowHealth(FatalDialog: false, Unresponsive: true), health);
        Assert.Equal([(nint)1], probed);
    }

    [Fact]
    public void Fatal_dialog_seen_before_a_hung_window_is_still_reported()
    {
        var health = WindowResponsiveness.Check(
            [1, 2, 3],
            hWnd => hWnd == 2,
            hWnd => hWnd == 1 ? WindowResponsiveness.FatalStartupErrorTitle : "Other");

        Assert.Equal(new WindowHealth(FatalDialog: true, Unresponsive: true), health);
    }
}
