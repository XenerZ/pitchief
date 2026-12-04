using Bunit;
using PitChief.Core.Radio;
using PitChief.Tests.TestSupport;
using PitChief.UI;
using PitChief.UI.Components;
using PitChief.Voice;

namespace PitChief.Tests.UI;

/// <summary>Settings → Voice: the voice engine, the own voices and adding one; the Start card's voice chip.</summary>
[Collection(UiCollection.Name)]
public sealed class VoiceLibraryUiTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private string Sample()
    {
        var sample = Path.Combine(_ctx.Root, "sample.wav");
        Directory.CreateDirectory(_ctx.Root);
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        return sample;
    }

    private VoiceInfo Voice(string name = "Ja") => _ctx.Voices.Add(name, Sample(), consent: true);

    private IRenderedComponent<AddVoiceForm> FilledForm()
    {
        _ctx.FilePicker.NextResult = Sample();
        var cut = _ctx.RenderWithServices<AddVoiceForm>();
        cut.Find("#add-voice-name").Input("Ja");
        cut.Find("#add-voice-file").Click();
        cut.Find("#add-voice-consent").Change(true);
        return cut;
    }

    [Fact]
    public void Engine_missing_offers_download_with_size_and_consent()
    {
        var cut = _ctx.RenderWithServices<VoiceEngineSection>();

        Assert.Contains("Nie zainstalowany", cut.Find("#engine-status").TextContent);
        cut.Find("#engine-install").Click();

        var consent = cut.Find("#engine-consent").TextContent;
        Assert.Contains("6 GB", consent);
        Assert.Contains(@"%LOCALAPPDATA%\PitChief\voicegen", consent);
        Assert.Empty(_ctx.InstallRunner.Calls);

        cut.Find("#engine-consent-yes").Click();

        cut.WaitForAssertion(() => Assert.Contains("Gotowy", cut.Find("#engine-status").TextContent));
        Assert.NotEmpty(_ctx.InstallRunner.Calls);
        Assert.NotEmpty(cut.FindAll("#engine-uninstall"));
    }

    [Fact]
    public void Installing_shows_progress()
    {
        _ctx.InstallRunner.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = _ctx.RenderWithServices<VoiceEngineSection>();

        cut.Find("#engine-install").Click();
        cut.Find("#engine-consent-yes").Click();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("#engine-progress")));
        Assert.Empty(cut.FindAll("#engine-install"));
        _ctx.InstallRunner.Hold.SetResult();
        cut.WaitForAssertion(() => Assert.Contains("Gotowy", cut.Find("#engine-status").TextContent));
    }

    [Fact]
    public void Ready_engine_enables_adding_voices()
    {
        var waiting = FilledForm();
        Assert.True(waiting.Find("#add-voice-submit").HasAttribute("disabled"));
        Assert.NotEmpty(waiting.FindAll("#add-voice-engine-hint"));
    }

    [Fact]
    public void Add_voice_requires_name_file_and_consent()
    {
        _ctx.MarkEngineReady();
        _ctx.FilePicker.NextResult = Sample();
        var cut = _ctx.RenderWithServices<AddVoiceForm>();
        Assert.True(cut.Find("#add-voice-submit").HasAttribute("disabled"));

        cut.Find("#add-voice-name").Input("Ja");
        Assert.True(cut.Find("#add-voice-submit").HasAttribute("disabled"));
        cut.Find("#add-voice-file").Click();
        Assert.Contains("sample.wav", cut.Find("#add-voice-file-name").TextContent);
        Assert.True(cut.Find("#add-voice-submit").HasAttribute("disabled"));
        cut.Find("#add-voice-consent").Change(true);

        Assert.False(cut.Find("#add-voice-submit").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("#add-voice-engine-hint"));
    }

    [Fact]
    public void Adding_a_voice_queues_its_language()
    {
        _ctx.MarkEngineReady();
        var cut = FilledForm();

        cut.Find("#add-voice-submit").Click();

        cut.WaitForAssertion(() => Assert.Equal(2, _ctx.Voices.List().Count));
        var voice = _ctx.Voices.List()[1];
        Assert.Equal("Ja", voice.Name);
        Assert.Equal("queued", _ctx.VoiceGen.StateOf(voice.Id, "pl").Status);
        Assert.Single(_ctx.VoiceEngine.Samples);
        cut.WaitForAssertion(() => Assert.Equal("", cut.Find("#add-voice-name").GetAttribute("value")));
    }

    [Fact]
    public void A_bad_sample_shows_the_error()
    {
        _ctx.MarkEngineReady();
        _ctx.VoiceEngine.SampleError = "too short";
        var cut = FilledForm();

        cut.Find("#add-voice-submit").Click();

        cut.WaitForAssertion(() => Assert.Contains("too short", cut.Find("#add-voice-error").TextContent));
        Assert.Single(_ctx.Voices.List());
    }

    [Fact]
    public void Selecting_a_voice_makes_it_active()
    {
        var voice = Voice();
        var cut = _ctx.RenderWithServices<VoiceList>();

        cut.Find($".voice-row[data-voice='{voice.Id}'] input[type=radio]").Change(true);

        Assert.Equal(voice.Id, _ctx.SettingsStore.Load().ActiveVoice);
        Assert.Equal("Ja", _ctx.Radio.ActiveVoiceName);
        cut.Find($".voice-row[data-voice='{VoiceInfo.BuiltInId}'] input[type=radio]").Change(true);
        Assert.Null(_ctx.SettingsStore.Load().ActiveVoice);
    }

    [Fact]
    public async Task A_generating_voice_shows_the_time_left()
    {
        _ctx.MarkEngineReady();
        Directory.CreateDirectory(_ctx.VoiceFolder);
        File.WriteAllLines(Path.Combine(_ctx.VoiceFolder, "phrases.pl.txt"),
            [$"{PhraseIds.SpotLeft}\tlewa", $"{PhraseIds.SpotClear}\tczysto", "acknowledge/OK\tokej"]);
        var voice = Voice();
        using var hold = new ManualResetEventSlim();
        _ctx.VoiceEngine.BeforeSay = n => { if (n == 1) hold.Wait(TimeSpan.FromSeconds(10)); };
        await _ctx.VoiceGen.StartAsync(CancellationToken.None);
        var cut = _ctx.RenderWithServices<VoiceList>();

        _ctx.VoiceGen.Enqueue(voice.Id, "pl");

        try
        {
            cut.WaitForAssertion(() =>
            {
                var progress = cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-progress").TextContent;
                Assert.Contains("1/3", progress);
                Assert.Contains("jeszcze ok.", progress);
            }, TimeSpan.FromSeconds(10));
        }
        finally
        {
            hold.Set();
        }
    }

    [Fact]
    public async Task Voice_rows_show_progress_and_rules_ready()
    {
        _ctx.MarkEngineReady();
        Directory.CreateDirectory(_ctx.VoiceFolder);
        File.WriteAllLines(Path.Combine(_ctx.VoiceFolder, "phrases.pl.txt"),
            [$"{PhraseIds.SpotLeft}\tlewa", $"{PhraseIds.SpotClear}\tczysto", "acknowledge/OK\tokej"]);
        var voice = Voice();
        await _ctx.VoiceGen.StartAsync(CancellationToken.None);
        var cut = _ctx.RenderWithServices<VoiceList>();

        _ctx.VoiceGen.Enqueue(voice.Id, "pl");

        cut.WaitForAssertion(() =>
        {
            var progress = cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-progress").TextContent;
            Assert.Contains("3/3", progress);
            Assert.Contains("Frazy do jazdy gotowe", progress);
        }, TimeSpan.FromSeconds(10));
        OpenMenu(cut, voice);
        Assert.NotEmpty(cut.FindAll($".voice-row[data-voice='{voice.Id}'] .voice-generate-en"));
    }

    private static void OpenMenu(IRenderedComponent<VoiceList> cut, VoiceInfo voice)
        => cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-menu-toggle").Click();

    [Fact]
    public void A_voices_actions_hide_under_one_menu_button()
    {
        _ctx.MarkEngineReady();
        var voice = Voice();
        _ctx.VoiceGen.Enqueue(voice.Id, "pl");
        var cut = _ctx.RenderWithServices<VoiceList>();
        var row = $".voice-row[data-voice='{voice.Id}']";

        Assert.Single(cut.FindAll($"{row} button"));
        var toggle = cut.Find($"{row} .voice-menu-toggle");
        Assert.Equal("false", toggle.GetAttribute("aria-expanded"));
        Assert.Equal("menu", toggle.GetAttribute("aria-haspopup"));
        Assert.Empty(cut.FindAll($"{row} .voice-pause, {row} .voice-delete, {row} .voice-phrases"));

        toggle.Click();

        Assert.Equal("true", cut.Find($"{row} .voice-menu-toggle").GetAttribute("aria-expanded"));
        Assert.NotEmpty(cut.FindAll($"{row} [role=menu] .voice-pause"));
        Assert.NotEmpty(cut.FindAll($"{row} [role=menu] .voice-delete"));
        Assert.NotEmpty(cut.FindAll($"{row} [role=menu] .voice-phrases"));

        cut.Find($"{row} .menu-backdrop").Click();
        Assert.Empty(cut.FindAll($"{row} [role=menu]"));
    }

    [Fact]
    public void Choosing_a_menu_item_closes_the_menu()
    {
        _ctx.MarkEngineReady();
        var voice = Voice();
        _ctx.VoiceGen.Enqueue(voice.Id, "pl");
        var cut = _ctx.RenderWithServices<VoiceList>();

        OpenMenu(cut, voice);
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-pause").Click();

        Assert.Empty(cut.FindAll($".voice-row[data-voice='{voice.Id}'] [role=menu]"));
    }

    [Fact]
    public async Task A_voice_whose_sample_is_being_checked_offers_no_actions()
    {
        _ctx.MarkEngineReady();
        var check = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ctx.VoiceEngine.BeforeLoad = () => check.Task;
        var cut = _ctx.RenderWithServices<VoiceList>();

        var adding = _ctx.VoiceGen.AddVoiceAsync("Ja", Sample(), true, "pl", CancellationToken.None);

        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".voice-row").Count));
        var row = cut.FindAll(".voice-row")[1];
        Assert.Contains("Sprawdzam próbkę", row.QuerySelector(".voice-progress")!.TextContent);
        Assert.Empty(row.QuerySelectorAll("button"));
        check.SetResult();
        await adding;
    }

    [Fact]
    public void A_queued_voice_can_be_paused_and_resumed()
    {
        _ctx.MarkEngineReady();
        var voice = Voice();
        _ctx.VoiceGen.Enqueue(voice.Id, "pl");
        var cut = _ctx.RenderWithServices<VoiceList>();

        OpenMenu(cut, voice);
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-pause").Click();

        Assert.Equal("paused", _ctx.VoiceGen.StateOf(voice.Id, "pl").Status);
        OpenMenu(cut, voice);
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-resume").Click();
        Assert.Equal("queued", _ctx.VoiceGen.StateOf(voice.Id, "pl").Status);
    }

    [Fact]
    public void A_voice_never_generated_offers_its_own_language()
    {
        var voice = Voice();
        var cut = _ctx.RenderWithServices<VoiceList>();

        OpenMenu(cut, voice);
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-generate-pl").Click();

        Assert.Equal("queued", _ctx.VoiceGen.StateOf(voice.Id, "pl").Status);
    }

    [Fact]
    public void Deleting_asks_first()
    {
        var voice = Voice();
        var cut = _ctx.RenderWithServices<VoiceList>();

        OpenMenu(cut, voice);
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-delete").Click();

        Assert.NotNull(_ctx.Voices.Find(voice.Id));
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-delete-yes").Click();
        cut.WaitForAssertion(() => Assert.Null(_ctx.Voices.Find(voice.Id)));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll($".voice-row[data-voice='{voice.Id}']")));
        Assert.Empty(cut.FindAll($".voice-row[data-voice='{VoiceInfo.BuiltInId}'] .voice-delete"));
    }

    [Fact]
    public void Start_card_shows_the_active_voice_name()
    {
        var voice = Voice("Bartek");
        _ctx.SaveSettings(_ctx.SettingsStore.Load() with { ActiveVoice = voice.Id });

        var cut = _ctx.RenderWithServices<OwnSpotterCard>();

        var chip = cut.Find("#own-spotter-language").TextContent;
        Assert.Contains("Bartek", chip);
        Assert.Contains("Polski", chip);
    }

    [Fact]
    public void Texts_in_english()
    {
        _ctx.State.SetCulture(AppState.English);

        var engine = _ctx.RenderWithServices<VoiceEngineSection>();
        var form = _ctx.RenderWithServices<AddVoiceForm>();
        var list = _ctx.RenderWithServices<VoiceList>();

        Assert.Contains("Not installed", engine.Find("#engine-status").TextContent);
        engine.Find("#engine-install").Click();
        Assert.Contains("About 6 GB", engine.Find("#engine-consent").TextContent);
        Assert.Contains("Add a voice", form.Markup);
        Assert.Contains("This is my voice", form.Markup);
        Assert.Contains("Voices", list.Markup);
    }
}
