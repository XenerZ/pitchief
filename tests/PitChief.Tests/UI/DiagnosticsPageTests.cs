using System.Text;
using Bunit;
using PitChief.Bridge.Recording;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class DiagnosticsPageTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static string Telemetry() => PitChief.Tests.Bridge.SimHubJson.Game(3);

    [Fact]
    public void Diagnostics_shows_stats_and_nothing_of_crewchief()
    {
        var service = _ctx.Bridge.Service;
        service.OnSimHub(Telemetry(), null, _ctx.Clock.UtcNow);
        service.OnSimHub("not json", null, _ctx.Clock.UtcNow);
        service.ProcessPending();
        _ctx.Monitor.Poll();

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.Equal("2", cut.Find("#simhub-total").TextContent.Trim());
        Assert.Equal("1", cut.Find("#parse-errors").TextContent.Trim());
        Assert.Contains("Le Mans", cut.Find("#session-key").TextContent);
        Assert.Contains("Porsche 963", cut.Find("#session-key").TextContent);
        Assert.Empty(cut.FindAll("#cc-online"));
        Assert.Empty(cut.FindAll("#radio-log"));
        Assert.Empty(cut.FindAll("#crewchief-log"));
        Assert.DoesNotContain("CrewChief", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Diagnostics_updates_when_the_monitor_polls()
    {
        var cut = _ctx.RenderWithServices<Diagnostics>();
        Assert.Equal("0", cut.Find("#simhub-total").TextContent.Trim());

        _ctx.Bridge.Service.OnSimHub(Telemetry(), null, _ctx.Clock.UtcNow);
        _ = Task.Run(_ctx.Monitor.Poll);

        cut.WaitForAssertion(() => Assert.Equal("1", cut.Find("#simhub-total").TextContent.Trim()), Timeout);
    }

    [Fact]
    public void Diagnostics_shows_simhub_card_and_no_mqtt()
    {
        _ctx.SimHub.State = PitChief.Core.Race.SimSourceState.Live;
        _ctx.SimHub.UpdateHz = 10;
        _ctx.Monitor.Poll();

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.Contains("10 Hz", cut.Find("#simhub-state").TextContent);
        Assert.Empty(cut.FindAll("#radio-test"));
        Assert.DoesNotContain("MQTT", cut.Markup);
    }

    [Fact]
    public async Task Records_a_session_to_the_recordings_folder()
    {
        var cut = _ctx.RenderWithServices<Diagnostics>();

        cut.Find("#record-start").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#record-stop")), Timeout);
        Assert.NotNull(_ctx.Bridge.Service.Recorder);

        _ctx.Bridge.Service.OnSimHub(Telemetry(), null, _ctx.Clock.UtcNow);
        cut.Find("#record-stop").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#record-start")), Timeout);

        Assert.Null(_ctx.Bridge.Service.Recorder);
        var file = Assert.Single(Directory.GetFiles(_ctx.RecordingsFolder, "session-*.pcrec"));
        Assert.Matches(@"session-\d{8}-\d{6}\.pcrec$", file);
        Assert.Contains(Path.GetFileName(file), cut.Find("#recording-path").TextContent);

        // The file holds the message: replaying it delivers one event.
        var sink = new CountingInput();
        Assert.Equal(1, await new SessionReplayer().ReplayAsync(file, sink, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Replays_a_recording_into_the_bridge()
    {
        var path = Path.Combine(_ctx.RecordingsFolder, "session-test.pcrec");
        var recorder = new SessionRecorder(_ctx.Clock);
        await recorder.StartAsync(path);
        recorder.OnSimHub(Telemetry(), null, _ctx.Clock.UtcNow);
        await recorder.StopAsync();

        _ctx.FilePicker.NextResult = path;
        var cut = _ctx.RenderWithServices<Diagnostics>();

        cut.Find("#replay-speed").Change("0");
        cut.Find("#replay-button").Click();

        cut.WaitForAssertion(() => Assert.Contains("Odtworzono zdarzeń: 1", cut.Find("#replay-status").TextContent), Timeout);
        _ctx.Bridge.Service.ProcessPending();
        _ctx.Monitor.Poll();
        cut.WaitForAssertion(() =>
        {
            Assert.Equal("1", cut.Find("#simhub-total").TextContent.Trim());
        }, Timeout);
    }

    [Fact]
    public void Failed_replay_shows_the_error_and_resumes_live_input()
    {
        _ctx.FilePicker.NextResult = Path.Combine(_ctx.RecordingsFolder, "missing.pcrec");
        var cut = _ctx.RenderWithServices<Diagnostics>();

        cut.Find("#replay-button").Click();

        cut.WaitForAssertion(() => Assert.Contains("Odtwarzanie nie powiodło się", cut.Find("#replay-status").TextContent), Timeout);
        Assert.False(_ctx.Bridge.IsReplaying);
        _ctx.Bridge.Service.OnSimHub(Telemetry(), null, _ctx.Clock.UtcNow);
        Assert.Equal(1, _ctx.Bridge.Service.Stats.SnapshotsTotal);
        Assert.NotNull(cut.Find("#replay-button")); // usable again
    }

    [Fact]
    public void File_picker_failure_is_shown_not_thrown()
    {
        _ctx.FilePicker.Throw = new InvalidOperationException("dialog broke");
        var cut = _ctx.RenderWithServices<Diagnostics>();

        cut.Find("#replay-button").Click();

        Assert.Contains("dialog broke", cut.Find("#replay-status").TextContent);
        Assert.False(_ctx.Bridge.IsReplaying);
    }

    [Fact]
    public void Replay_button_disabled_while_another_replay_runs()
    {
        _ctx.Bridge.Service.BeginReplay();
        try
        {
            var cut = _ctx.RenderWithServices<Diagnostics>();
            Assert.True(cut.Find("#replay-button").HasAttribute("disabled"));
        }
        finally
        {
            _ctx.Bridge.Service.EndReplay();
        }
    }

    [Fact]
    public void Shows_last_lines_of_the_pitchief_log()
    {
        Directory.CreateDirectory(_ctx.LogsFolder);
        File.WriteAllLines(Path.Combine(_ctx.LogsFolder, "pitchief-20261030.log"), ["first", "PitChief last line"]);

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.Contains("PitChief last line", cut.Find("#pitchief-log").TextContent);
    }

    [Fact]
    public void Nav_menu_links_to_diagnostics()
    {
        var cut = _ctx.RenderWithServices<NavMenu>();

        Assert.Contains(cut.FindAll("a"), a => a.GetAttribute("href") == "diagnostics" && a.TextContent.Contains("Diagnostyka"));
    }

    private sealed class CountingInput : PitChief.Bridge.IBridgeInput
    {
        public int Count { get; private set; }

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt) => Count++;
    }

    [Fact]
    public void Diagnostics_shows_the_telemetry_store_state_localized()
    {
        _ctx.Monitor.Poll();
        var cut = _ctx.RenderWithServices<Diagnostics>();
        Assert.Equal("OK", cut.Find("#telemetry-store").TextContent.Trim());
        Assert.True(cut.Find("#telemetry-store").ClassList.Contains("ok"));

        _ctx.TelemetryStore.Problem = PitChief.Telemetry.Storage.TelemetryStoreProblem.Unavailable;
        _ctx.TelemetryStore.LastError = "SQLite Error 14: unable to open database file";
        _ctx.Monitor.Poll();

        cut.WaitForAssertion(() => Assert.Contains("Baza telemetrii jest niedostępna", cut.Find("#telemetry-store").TextContent));
        Assert.True(cut.Find("#telemetry-store").ClassList.Contains("error"));
        Assert.DoesNotContain("SQLite Error", cut.Markup);
    }

    [Fact]
    public void Diagnostics_deletes_old_rival_data_and_reports_the_count()
    {
        _ctx.TelemetryStore.FieldLapsToDelete = 7;
        var cut = _ctx.RenderWithServices<Diagnostics>();
        Assert.Equal("30", cut.Find("#field-days").GetAttribute("value"));

        cut.Find("#field-days").Change("0");
        cut.Find("#delete-field-data").Click();

        cut.WaitForAssertion(() => Assert.Contains("7", cut.Find("#field-data-result").TextContent));
        Assert.Equal(TimeSpan.Zero, _ctx.TelemetryStore.DeletedFieldDataOlderThan);   // 0 days: every rival lap
    }

    [Fact]
    public void Rejected_day_counts_are_not_used_and_not_left_on_screen()
    {
        // Final review: "-1" stayed in the box while Delete used the last valid value (possibly 0 = everything).
        var cut = _ctx.RenderWithServices<Diagnostics>();

        cut.Find("#field-days").Change("-1");
        Assert.Equal("30", cut.Find("#field-days").GetAttribute("value"));
        cut.Find("#field-days").Change("");
        Assert.Equal("30", cut.Find("#field-days").GetAttribute("value"));
        cut.Find("#delete-field-data").Click();

        cut.WaitForAssertion(() => Assert.Equal(TimeSpan.FromDays(30), _ctx.TelemetryStore.DeletedFieldDataOlderThan));
    }

    [Fact]
    public void Player_rows_are_tinted_with_a_colour_that_exists_outside_the_orb()
    {
        // Final review: rgba(var(--orb), …) is undefined outside .orb, so the highlight was transparent.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PitChief.sln"))) dir = dir.Parent;
        var css = File.ReadAllText(Path.Combine(dir!.FullName, "src", "PitChief.UI", "wwwroot", "app.css"));

        foreach (var selector in new[] { ".standings-table .driver-row.me td", ".field-table tr.me td" })
        {
            var start = css.IndexOf(selector + " {", StringComparison.Ordinal);
            Assert.True(start >= 0, selector);
            var rule = css[start..css.IndexOf('}', start)];
            Assert.Contains("background", rule);
            Assert.DoesNotContain("var(--orb)", rule);
        }
    }
}
