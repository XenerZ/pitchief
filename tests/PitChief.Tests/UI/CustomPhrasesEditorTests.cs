using Bunit;
using PitChief.Tests.TestSupport;
using PitChief.UI;
using PitChief.UI.Components;
using PitChief.Voice;

namespace PitChief.Tests.UI;

/// <summary>Settings → Voice → a voice's own phrases (S4a3).</summary>
[Collection(UiCollection.Name)]
public sealed class CustomPhrasesEditorTests : IDisposable
{
    private readonly UiTestContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private VoiceInfo Voice()
    {
        var sample = Path.Combine(_ctx.Root, "sample.wav");
        Directory.CreateDirectory(_ctx.Root);
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        return _ctx.Voices.Add("Ja", sample, consent: true);
    }

    private IRenderedComponent<VoiceList> Open(VoiceInfo voice)
    {
        var cut = _ctx.RenderWithServices<VoiceList>();
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-menu-toggle").Click();
        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-phrases").Click();
        return cut;
    }

    [Fact]
    public void Own_voices_have_a_phrases_button_and_the_built_in_one_has_not()
    {
        var voice = Voice();
        var cut = _ctx.RenderWithServices<VoiceList>();

        cut.Find($".voice-row[data-voice='{voice.Id}'] .voice-menu-toggle").Click();
        Assert.NotEmpty(cut.FindAll($".voice-row[data-voice='{voice.Id}'] .voice-phrases"));
        Assert.Empty(cut.FindAll($".voice-row[data-voice='{VoiceInfo.BuiltInId}'] .voice-menu-toggle"));
        Assert.Empty(cut.FindAll($"#phrases-{voice.Id}"));
    }

    [Fact]
    public void Chattiness_is_saved_at_once()
    {
        var voice = Voice();
        var cut = Open(voice);

        cut.Find("#phrases-chattiness").Change("often");

        cut.WaitForAssertion(() => Assert.Equal(Chattiness.Often, _ctx.Voices.Find(voice.Id)!.Chattiness));
    }

    [Fact]
    public void Adding_and_saving_a_follow_up_queues_generation()
    {
        _ctx.MarkEngineReady();
        var voice = Voice();
        var cut = Open(voice);

        cut.Find("#phrases-add").Click();
        cut.Find(".phrase-row .phrase-text").Change("Pyszności!");
        cut.Find(".phrase-row .phrase-moment[data-moment='personalBest']").Change(true);
        cut.Find("#phrases-save").Click();

        cut.WaitForAssertion(() =>
        {
            var phrase = Assert.Single(_ctx.Voices.Find(voice.Id)!.CustomPhrases);
            Assert.Equal(("custom/1", "Pyszności!", CustomPhraseKind.FollowUp, "pl"), (phrase.Id, phrase.Text, phrase.Kind, phrase.Language));
            Assert.Equal([PhraseMoment.PersonalBest], phrase.Moments);
        });
        Assert.Equal("queued", _ctx.VoiceGen.StateOf(voice.Id, "pl").Status);
        cut.WaitForAssertion(() => Assert.Contains("w kolejce", cut.Find(".phrase-row .phrase-state").TextContent));
    }

    [Fact]
    public void Speed_and_expression_are_saved_with_the_phrase()
    {
        var voice = Voice();
        var cut = Open(voice);

        cut.Find("#phrases-add").Click();
        cut.Find(".phrase-row .phrase-text").Change("Rozmaryn.");
        cut.Find(".phrase-row .phrase-kind").Change("aside");
        cut.Find(".phrase-row .phrase-speed").Change("1.2");
        cut.Find(".phrase-row .phrase-expression").Change("0.7");
        cut.Find("#phrases-save").Click();

        cut.WaitForAssertion(() =>
        {
            var phrase = Assert.Single(_ctx.Voices.Find(voice.Id)!.CustomPhrases);
            Assert.Equal((1.2, 0.7), (phrase.Speed, phrase.Expression));
        });
        Assert.Equal("1.2", cut.Find(".phrase-row .phrase-speed").GetAttribute("value"));
        Assert.Contains("1,20", cut.Find(".phrase-row .phrase-speed-value").TextContent);
    }

    [Fact]
    public void A_follow_up_without_a_moment_is_not_saved()
    {
        var voice = Voice();
        var cut = Open(voice);

        cut.Find("#phrases-add").Click();
        cut.Find(".phrase-row .phrase-text").Change("Pyszności!");
        cut.Find("#phrases-save").Click();

        Assert.Contains("momentu", cut.Find("#phrases-error").TextContent);
        Assert.Empty(_ctx.Voices.Find(voice.Id)!.CustomPhrases);
    }

    [Fact]
    public void Too_long_text_shows_the_error()
    {
        var voice = Voice();
        var cut = Open(voice);

        cut.Find("#phrases-add").Click();
        cut.Find(".phrase-row .phrase-kind").Change("aside");
        cut.Find(".phrase-row .phrase-text").Change(new string('a', VoiceLibrary.MaxPhraseLength + 1));
        cut.Find("#phrases-save").Click();

        Assert.Contains("200", cut.Find("#phrases-error").TextContent);
        Assert.Empty(_ctx.Voices.Find(voice.Id)!.CustomPhrases);
    }

    [Fact]
    public void Ready_phrases_can_be_played()
    {
        var voice = Voice();
        _ctx.Voices.SavePhrases(voice.Id, Chattiness.Sometimes, [new CustomPhrase("", "Rozmaryn.", CustomPhraseKind.Aside, [], "pl")]);
        var pack = _ctx.Voices.PackFolder(voice.Id, "pl");
        Directory.CreateDirectory(pack);
        File.WriteAllBytes(Path.Combine(pack, "custom__1__1.wav"), VoicePackFolder.SilentWav());
        var cut = Open(voice);

        Assert.Contains("gotowa", cut.Find(".phrase-row .phrase-state").TextContent);
        cut.Find(".phrase-row .phrase-play").Click();

        cut.WaitForAssertion(() => Assert.EndsWith("custom__1__1.wav", Assert.Single(_ctx.Audio.PlayedFiles), StringComparison.Ordinal));
    }

    [Fact]
    public void Deleting_a_phrase_and_saving_removes_it()
    {
        var voice = Voice();
        _ctx.Voices.SavePhrases(voice.Id, Chattiness.Sometimes,
        [
            new CustomPhrase("", "jeden", CustomPhraseKind.Aside, [], "pl"),
            new CustomPhrase("", "dwa", CustomPhraseKind.Aside, [], "pl"),
        ]);
        var cut = Open(voice);

        cut.FindAll(".phrase-row .phrase-delete")[0].Click();
        cut.Find("#phrases-save").Click();

        cut.WaitForAssertion(() => Assert.Equal(["dwa"], _ctx.Voices.Find(voice.Id)!.CustomPhrases.Select(p => p.Text)));
    }

    [Fact]
    public void Texts_in_english()
    {
        _ctx.State.SetCulture(AppState.English);
        var voice = Voice();
        var cut = Open(voice);
        cut.Find("#phrases-add").Click();

        cut.Find(".voice-menu-toggle").Click();
        Assert.Contains("Own phrases", cut.Find(".voice-phrases").TextContent);
        Assert.Contains("Chattiness", cut.Markup);
        Assert.Contains("Personal best", cut.Markup);
        Assert.Contains("Add phrase", cut.Find("#phrases-add").TextContent);
    }
}
