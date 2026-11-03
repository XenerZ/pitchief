using System.Text;
using Bunit;
using PitChief.Bridge.Recording;
using PitChief.Bridge.Spotter;
using PitChief.Core;
using PitChief.Supervisor;
using PitChief.UI.Layout;
using PitChief.UI.Pages;

namespace PitChief.Tests.UI;

[Collection(UiCollection.Name)]
public sealed class DiagnosticsPageTests : IDisposable
{
    private static readonly LaunchRequest LmuSpike = new("LMU", "PitChief-Spike");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly DateTimeOffset PhraseTime = new(2026, 10, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private static CrewChiefSharedSnapshot Snapshot(int status, long ticks, params SharedPhrase[] phrases)
        => new(status, 40, ticks, 0, phrases, IsPlaying: true);

    private static string Telemetry() => PitChief.Tests.Bridge.SimHubJson.Game(3);

    private void Feed(CrewChiefSharedSnapshot? snapshot)
    {
        _ctx.Bridge.Service.OnSharedMemory(snapshot);
        _ctx.Bridge.Service.ProcessPending();
    }

    private void SetRunning()
        => _ctx.Supervisor.Status = new SupervisorStatus(SupervisorState.Running, LmuSpike, null, []);

    private void WriteProfile(string name, string tts)
        => File.WriteAllText(
            Path.Combine(_ctx.ProfilesFolder, name + ".json"),
            "{ \"userSettings\": { \"tts_setting_listprop\": \"" + tts + "\" } }");

    [Fact]
    public void Diagnostics_shows_stats_and_radio_entries()
    {
        _ctx.Activate();
        var service = _ctx.Bridge.Service;
        service.OnSimHub(Telemetry(), null, _ctx.Clock.UtcNow);
        service.OnSimHub("not json", null, _ctx.Clock.UtcNow);
        Feed(Snapshot(2, 1234,
            new SharedPhrase(0, PhraseTime, "Jim", "Box this lap", PhraseVoice.Chief),
            new SharedPhrase(0, PhraseTime.AddSeconds(5), "Spotter", "Car left", PhraseVoice.Spotter)));
        _ctx.Monitor.Poll();

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.Equal("2", cut.Find("#simhub-total").TextContent.Trim());
        Assert.Equal("1", cut.Find("#parse-errors").TextContent.Trim());
        Assert.Contains("Le Mans", cut.Find("#session-key").TextContent);
        Assert.Contains("Porsche 963", cut.Find("#session-key").TextContent);
        Assert.Equal("2", cut.Find("#shm-update-status").TextContent.Trim());
        Assert.Equal("1234", cut.Find("#shm-tick-count").TextContent.Trim());
        Assert.Contains("Tak", cut.Find("#shm-is-playing").TextContent);
        Assert.Contains("online", cut.Find("#cc-online").TextContent);

        var entries = cut.FindAll("#radio-log .radio-entry");
        Assert.Equal(2, entries.Count);
        Assert.Contains("Car left", entries[0].TextContent); // newest first
        Assert.Contains("Spotter", entries[0].QuerySelector(".voice")!.TextContent);
        Assert.Contains("Box this lap", entries[1].TextContent);
        Assert.Contains("Szef", entries[1].QuerySelector(".voice")!.TextContent);
    }

    [Fact]
    public void Diagnostics_updates_when_the_monitor_polls()
    {
        _ctx.Activate();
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
        _ctx.Activate();
        _ctx.Monitor.Poll();

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.Contains("10 Hz", cut.Find("#simhub-state").TextContent);
        Assert.Empty(cut.FindAll("#radio-test"));
        Assert.DoesNotContain("MQTT", cut.Markup);
    }

    [Fact]
    public void Shows_tts_hint_only_when_profile_tts_is_never()
    {
        WriteProfile("Cicho", "NEVER");
        WriteProfile("Glosno", "ONLY_WHEN_NECESSARY");
        _ctx.SaveSettings(new AppSettings { LastProfile = "Cicho" });
        _ctx.Activate();

        var quiet = _ctx.RenderWithServices<Diagnostics>();
        Assert.Contains("ONLY_WHEN_NECESSARY", quiet.Find("#tts-hint").TextContent);

        _ctx.SaveSettings(new AppSettings { LastProfile = "Glosno" });
        var loud = _ctx.Render<Diagnostics>();
        Assert.Empty(loud.FindAll("#tts-hint"));
    }

    [Fact]
    public void Tts_hint_follows_the_profile_crewchief_runs()
    {
        WriteProfile("Cicho", "NEVER");
        _ctx.SaveSettings(new AppSettings { LastProfile = "PitChief-Spike" });
        _ctx.Supervisor.Status = new SupervisorStatus(SupervisorState.Running, new LaunchRequest("LMU", "Cicho"), null, []);
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.NotNull(cut.Find("#tts-hint"));
    }

    [Fact]
    public async Task Records_a_session_to_the_recordings_folder()
    {
        _ctx.Activate();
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
        recorder.OnSharedMemory(Snapshot(2, 50, new SharedPhrase(0, PhraseTime, "Spotter", "Clear all round", PhraseVoice.Spotter)));
        recorder.OnSimHub(Telemetry(), null, _ctx.Clock.UtcNow);
        await recorder.StopAsync();

        _ctx.FilePicker.NextResult = path;
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Diagnostics>();

        cut.Find("#replay-speed").Change("0");
        cut.Find("#replay-button").Click();

        cut.WaitForAssertion(() => Assert.Contains("Odtworzono zdarzeń: 2", cut.Find("#replay-status").TextContent), Timeout);
        _ctx.Bridge.Service.ProcessPending();
        _ctx.Monitor.Poll();
        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Clear all round", cut.Find("#radio-log").TextContent);
            Assert.Equal("1", cut.Find("#simhub-total").TextContent.Trim());
        }, Timeout);
    }

    [Fact]
    public void Failed_replay_shows_the_error_and_resumes_live_input()
    {
        _ctx.FilePicker.NextResult = Path.Combine(_ctx.RecordingsFolder, "missing.pcrec");
        _ctx.Activate();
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
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<Diagnostics>();

        cut.Find("#replay-button").Click();

        Assert.Contains("dialog broke", cut.Find("#replay-status").TextContent);
        Assert.False(_ctx.Bridge.IsReplaying);
    }

    [Fact]
    public void Replay_button_disabled_while_another_replay_runs()
    {
        _ctx.Activate();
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
    public void Replay_disabled_while_crewchief_running()
    {
        SetRunning();
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.True(cut.Find("#replay-button").HasAttribute("disabled"));
        Assert.NotNull(cut.Find("#replay-hint"));
    }

    [Fact]
    public async Task Shows_waiting_for_telemetry_info_with_checklist()
    {
        _ctx.SimHub.State = PitChief.Core.Race.SimSourceState.NoGame;   // SimHub answers, the game is in its menu
        SetRunning();
        _ctx.Activate();
        await _ctx.StartBridgeAsync(Snapshot(2, 10));
        for (var i = 0; i <= 16; i++)
        {
            _ctx.Monitor.Poll();
            _ctx.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        var cut = _ctx.RenderWithServices<Diagnostics>();

        var info = cut.Find("#waiting-telemetry");
        Assert.Contains("info", info.ClassList);
        Assert.DoesNotContain("warn", info.ClassList);
        Assert.Contains("Czekam na dane gry z SimHub…", info.TextContent);
        Assert.Contains("Content Manager", info.TextContent);
        Assert.Equal(3, info.QuerySelectorAll("li").Length);
    }

    [Fact]
    public void Shows_last_lines_of_pitchief_and_crewchief_logs()
    {
        Directory.CreateDirectory(_ctx.LogsFolder);
        File.WriteAllLines(Path.Combine(_ctx.LogsFolder, "pitchief-20261030.log"), ["first", "PitChief last line"]);
        Directory.CreateDirectory(_ctx.Install.Paths.DebugLogsFolder);
        File.WriteAllLines(Path.Combine(_ctx.Install.Paths.DebugLogsFolder, "console_2026.txt"), ["CrewChief last line"]);
        _ctx.Activate();

        var cut = _ctx.RenderWithServices<Diagnostics>();

        Assert.Contains("PitChief last line", cut.Find("#pitchief-log").TextContent);
        Assert.Contains("CrewChief last line", cut.Find("#crewchief-log").TextContent);
    }

    [Fact]
    public void Nav_menu_links_to_diagnostics()
    {
        _ctx.Activate();
        var cut = _ctx.RenderWithServices<NavMenu>();

        Assert.Contains(cut.FindAll("a"), a => a.GetAttribute("href") == "diagnostics" && a.TextContent.Contains("Diagnostyka"));
    }

    private sealed class CountingInput : PitChief.Bridge.IBridgeInput
    {
        public int Count { get; private set; }

        public void OnSimHub(string gameData, string? leaderboard, DateTimeOffset receivedAt) => Count++;

        public void OnSharedMemory(CrewChiefSharedSnapshot? snapshot) => Count++;
    }

    [Fact]
    public void Diagnostics_shows_the_telemetry_store_state_localized()
    {
        _ctx.Activate();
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
        _ctx.Activate();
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
        _ctx.Activate();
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
