using PitChief.Tests.Fakes;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>The voicegen process protocol (JSON per line), its time limit and restarts — on a fake process.</summary>
public sealed class ChatterboxEngineTests
{
    // A temp folder: StartAsync creates <engine>\home (never a real drive root).
    private static readonly string EngineFolder = Path.Combine(Path.GetTempPath(), "pitchief-engine-" + Guid.NewGuid().ToString("N"));
    private readonly FakeVoiceProcessFactory _factory = new();
    private readonly LogSink<ChatterboxEngine> _log = new();
    private TaskCompletionSource _timeout = new();

    private ChatterboxEngine Engine() => new(_factory, EngineFolder, _log, TimeProvider.System)
    {
        ScriptPath = @"C:\PitChiefTest\voicegen.py",
        Wait = (_, ct) => _timeout.Task.WaitAsync(ct),
    };

    [Fact]
    public async Task An_engine_that_dies_before_its_hello_says_why()
    {
        // VM: "The voice engine did not answer." and nothing else; the reason was only in the log.
        _factory.DieOn = cmd => (string?)cmd["cmd"] == "hello";
        _factory.Errors = "OSError: [WinError 126] The specified module could not be found. Error loading \"c10.dll\"";
        await using var engine = Engine();

        var error = await Assert.ThrowsAsync<VoiceEngineFailedException>(() => engine.StartAsync(CancellationToken.None));

        Assert.StartsWith("The voice engine did not answer.", error.Message, StringComparison.Ordinal);
        Assert.Contains("c10.dll", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_says_hello_and_reports_the_device()
    {
        await using var engine = Engine();

        var hello = await engine.StartAsync(CancellationToken.None);

        Assert.Equal("cuda", hello.Device);
        Assert.Equal(10.0, hello.VramTotalGb);
        var start = Assert.Single(_factory.Starts);
        Assert.Equal(Path.Combine(EngineFolder, "venv", "Scripts", "python.exe"), start.Python);
        Assert.Equal(@"C:\PitChiefTest\voicegen.py", start.Script);
    }

    [Fact]
    public async Task Say_sends_the_text_language_file_and_settings()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);

        var result = await engine.SayAsync("lewa", "pl", @"C:\out\a.wav", 1.2, 0.9, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(1.5, result.Seconds);
        var say = _factory.Commands.Last();
        Assert.Equal("say", (string?)say["cmd"]);
        Assert.Equal("lewa", (string?)say["text"]);
        Assert.Equal("pl", (string?)say["lang"]);
        Assert.Equal(@"C:\out\a.wav", (string?)say["out"]);
        Assert.Equal(0.5, (double)say["temperature"]!);
        Assert.Equal(0.3, (double)say["cfg"]!);
        Assert.Equal(1.2, (double)say["speed"]!);
        Assert.Equal(0.9, (double)say["exaggeration"]!);
    }

    [Fact]
    public async Task Paths_with_polish_letters_and_spaces_round_trip()
    {
        // Review Focus 1.
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);

        await engine.LoadVoiceAsync(@"C:\Głosy\mój głos.mp3", CancellationToken.None);
        await engine.SayAsync("żółta flaga, uważaj", "pl", @"C:\Głosy\Głos ligowy\pl\flags__yellow_flag__1.wav", 1.0, 0.5, CancellationToken.None);

        Assert.Equal(@"C:\Głosy\mój głos.mp3", (string?)_factory.Commands.Single(c => (string?)c["cmd"] == "voice")["sample"]);
        Assert.Equal("żółta flaga, uważaj", (string?)_factory.Commands.Last()["text"]);
        Assert.Equal(@"C:\Głosy\Głos ligowy\pl\flags__yellow_flag__1.wav", (string?)_factory.Commands.Last()["out"]);
    }

    [Fact]
    public async Task A_crashed_process_is_restarted_and_the_phrase_repeated()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        await engine.LoadVoiceAsync(@"C:s.wav", CancellationToken.None);
        var crashed = false;
        _factory.DieOn = cmd => (string?)cmd["cmd"] == "say" && !crashed && (crashed = true);

        var result = await engine.SayAsync("lewa", "pl", @"C:outa.wav", 1.0, 0.5, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(2, _factory.Starts.Count);
        var afterCrash = _factory.Commands.SkipWhile(c => (string?)c["cmd"] != "say").Skip(1).Select(c => (string?)c["cmd"]).ToList();
        Assert.Equal(["hello", "voice", "say"], afterCrash);
    }

    [Fact]
    public async Task No_answer_in_time_restarts_the_process()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        var silentOnce = true;
        _factory.SilentOn = cmd =>
        {
            if ((string?)cmd["cmd"] != "say" || !silentOnce) return false;
            silentOnce = false;
            _timeout.TrySetResult();
            return true;
        };

        var result = await engine.SayAsync("lewa", "pl", @"C:\out\a.wav", 1.0, 0.5, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(2, _factory.Starts.Count);
        Assert.Equal(ChatterboxEngine.AnswerTimeout, TimeSpan.FromSeconds(120));
    }

    [Fact]
    public async Task Three_restarts_in_a_row_fail_the_engine()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        _factory.SilentOn = cmd => (string?)cmd["cmd"] == "say";
        _timeout.TrySetResult();

        await Assert.ThrowsAsync<VoiceEngineFailedException>(() => engine.SayAsync("lewa", "pl", @"C:\out\a.wav", 1.0, 0.5, CancellationToken.None));
        Assert.Equal(1 + ChatterboxEngine.MaxRestarts, _factory.Starts.Count);
    }

    [Fact]
    public async Task Lines_that_are_not_answers_are_skipped()
    {
        // Seen for real: a library printed "loaded PerthNet ..." on stdout while the voice loaded.
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        _factory.Before = cmd => (string?)cmd["cmd"] == "voice" ? ["loaded PerthNet (Implicit) at step 250,000", ""] : [];

        Assert.Equal(20.0, await engine.LoadVoiceAsync(@"C:\s.wav", CancellationToken.None));
        var result = await engine.SayAsync("lewa", "pl", @"C:\out\a.wav", 1.0, 0.5, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(1.5, result.Seconds);
        Assert.Single(_factory.Starts);
    }

    [Fact]
    public async Task An_answer_to_an_older_command_is_not_taken_for_the_current_one()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        _factory.Before = cmd => (string?)cmd["cmd"] == "say" ? ["""{"id":-5,"ok":true,"seconds":7.0}"""] : [];

        var result = await engine.SayAsync("lewa", "pl", @"C:\out\a.wav", 1.0, 0.5, CancellationToken.None);

        Assert.Equal(1.5, result.Seconds);
        Assert.All(_factory.Commands, c => Assert.NotNull(c["id"]));
        Assert.Equal(_factory.Commands.Count, _factory.Commands.Select(c => (long)c["id"]!).Distinct().Count());
    }

    [Fact]
    public async Task A_cancelled_command_leaves_no_answer_behind_for_the_next_one()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        _factory.SilentOn = cmd => (string?)cmd["cmd"] == "voice";
        using var cancel = new CancellationTokenSource();
        var loading = engine.LoadVoiceAsync(@"C:\a.wav", cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loading);

        _factory.SilentOn = _ => false;
        Assert.Equal(20.0, await engine.LoadVoiceAsync(@"C:\b.wav", CancellationToken.None));
        Assert.True((await engine.SayAsync("lewa", "pl", @"C:\out\a.wav", 1.0, 0.5, CancellationToken.None)).Ok);
    }

    [Fact]
    public async Task Loading_a_voice_restarts_a_crashed_process()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        var dieOnce = true;
        _factory.DieOn = cmd =>
        {
            if ((string?)cmd["cmd"] != "voice" || !dieOnce) return false;
            dieOnce = false;
            return true;
        };

        Assert.Equal(20.0, await engine.LoadVoiceAsync(@"C:\s.wav", CancellationToken.None));
        Assert.Equal(2, _factory.Starts.Count);
    }

    [Fact]
    public async Task A_bad_sample_is_reported_not_thrown_as_a_crash()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        _factory.Answer = cmd => (string?)cmd["cmd"] == "voice" ? """{"ok":false,"error":"sample too short: 2.1 s"}""" : FakeVoiceProcessFactory.Default(cmd);

        var error = await Assert.ThrowsAsync<VoiceSampleException>(() => engine.LoadVoiceAsync(@"C:\s.wav", CancellationToken.None));

        Assert.Contains("too short", error.Message, StringComparison.Ordinal);
        Assert.Single(_factory.Starts);
    }

    [Fact]
    public async Task A_phrase_the_engine_refuses_is_a_failed_result()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);
        _factory.Answer = cmd => (string?)cmd["cmd"] == "say" ? """{"ok":false,"error":"CUDA out of memory"}""" : FakeVoiceProcessFactory.Default(cmd);

        var result = await engine.SayAsync("lewa", "pl", @"C:\out\a.wav", 1.0, 0.5, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("out of memory", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_engine_environment_keeps_files_out_of_the_user_profile()
    {
        await using var engine = Engine();
        await engine.StartAsync(CancellationToken.None);

        var env = _factory.Starts.Single().Environment;
        Assert.Equal(Path.Combine(EngineFolder, "hf"), env["HF_HOME"]);
        Assert.Equal(Path.Combine(EngineFolder, "home"), env["HOME"]);
        Assert.Equal(Path.Combine(EngineFolder, "home"), env["USERPROFILE"]);
        Assert.Equal("1", env["PYTHONUTF8"]);
        Assert.Equal("utf-8", env["PYTHONIOENCODING"]);
    }
}
