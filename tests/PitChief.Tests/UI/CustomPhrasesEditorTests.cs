using Bunit;
using Microsoft.AspNetCore.Components.Web;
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
    public void The_open_editor_has_a_title_and_an_X_that_closes_it()
    {
        var voice = Voice();
        var cut = Open(voice);
        var panel = $"#phrases-{voice.Id}";

        Assert.Equal("Własne frazy", cut.Find($"{panel} .phrases-head .phrases-title").TextContent.Trim());
        Assert.Equal("Zamknij", cut.Find($"{panel} .phrases-close").GetAttribute("aria-label"));

        cut.Find($"{panel} .phrases-close").Click();

        Assert.Empty(cut.FindAll(panel));
        Assert.Empty(cut.FindAll($".voice-row[data-voice='{voice.Id}'] [role=menu]"));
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

    // The moments are chosen from a dropdown that opens from an empty field (a multi-select).
    private static void PickMoment(IRenderedComponent<VoiceList> cut, string moment)
    {
        if (cut.FindAll(".phrase-row .moment-list").Count == 0) cut.Find(".phrase-row .moment-field").Click();
        cut.Find($".phrase-row .moment-option[data-moment='{moment}']").Click();
    }

    [Fact]
    public void Moments_are_an_empty_field_that_opens_a_list()
    {
        var voice = Voice();
        var cut = Open(voice);
        cut.Find("#phrases-add").Click();

        Assert.Empty(cut.FindAll(".phrase-row input.phrase-moment"));
        Assert.Empty(cut.FindAll(".phrase-row .moment-chip"));
        Assert.Empty(cut.FindAll(".phrase-row .moment-list"));
        var field = cut.Find(".phrase-row .moment-field");
        Assert.Equal("combobox", field.GetAttribute("role"));
        Assert.Equal("false", field.GetAttribute("aria-expanded"));

        field.Click();

        Assert.Equal("true", cut.Find(".phrase-row .moment-field").GetAttribute("aria-expanded"));
        var options = cut.FindAll(".phrase-row .moment-list [role=option]");
        Assert.Equal(Enum.GetValues<PhraseMoment>().Length, options.Count);
        Assert.All(options, o => Assert.Equal("false", o.GetAttribute("aria-selected")));
    }

    [Fact]
    public void A_picked_moment_becomes_a_chip_and_is_highlighted_in_the_list()
    {
        var voice = Voice();
        var cut = Open(voice);
        cut.Find("#phrases-add").Click();

        PickMoment(cut, "personalBest");
        PickMoment(cut, "lowFuel");

        Assert.Equal(["Najlepsze okrążenie", "Mało paliwa"], cut.FindAll(".phrase-row .moment-chip").Select(c => c.QuerySelector(".moment-chip-label")!.TextContent.Trim()));
        var picked = cut.Find(".phrase-row .moment-option[data-moment='personalBest']");
        Assert.Equal("true", picked.GetAttribute("aria-selected"));
        Assert.Contains("selected", picked.ClassList);
        Assert.Equal("false", cut.Find(".phrase-row .moment-option[data-moment='finish']").GetAttribute("aria-selected"));
        Assert.NotEmpty(cut.FindAll(".phrase-row .moment-list"));   // stays open for the next pick
    }

    [Fact]
    public void A_chip_removes_its_moment_and_choosing_it_again_does_too()
    {
        var voice = Voice();
        var cut = Open(voice);
        cut.Find("#phrases-add").Click();
        PickMoment(cut, "personalBest");
        PickMoment(cut, "finish");

        cut.Find(".phrase-row .moment-chip[data-moment='personalBest'] .moment-chip-remove").Click();
        Assert.Equal(["finish"], cut.FindAll(".phrase-row .moment-chip").Select(c => c.GetAttribute("data-moment")));

        PickMoment(cut, "finish");
        Assert.Empty(cut.FindAll(".phrase-row .moment-chip"));
    }

    [Fact]
    public void The_list_closes_on_click_away_and_on_escape()
    {
        var voice = Voice();
        var cut = Open(voice);
        cut.Find("#phrases-add").Click();
        cut.Find(".phrase-row .moment-field").Click();

        cut.Find(".phrase-row .menu-backdrop").Click();
        Assert.Empty(cut.FindAll(".phrase-row .moment-list"));

        cut.Find(".phrase-row .moment-field").Click();
        cut.Find(".phrase-row .moment-picker").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(cut.FindAll(".phrase-row .moment-list"));
    }

    [Fact]
    public void Saved_moments_show_as_chips()
    {
        var voice = _ctx.Voices.SavePhrases(Voice().Id, Chattiness.Sometimes, [new CustomPhrase("custom/1", "Hej", CustomPhraseKind.FollowUp, [PhraseMoment.Finish], "pl", CustomPhrase.DefaultSpeed, CustomPhrase.DefaultExpression)]);
        var cut = Open(voice);

        Assert.Equal(["finish"], cut.FindAll(".phrase-row .moment-chip").Select(c => c.GetAttribute("data-moment")));
    }

    [Fact]
    public void Adding_and_saving_a_follow_up_queues_generation()
    {
        _ctx.MarkEngineReady();
        var voice = Voice();
        var cut = Open(voice);

        cut.Find("#phrases-add").Click();
        cut.Find(".phrase-row .phrase-text").Change("Pyszności!");
        PickMoment(cut, "personalBest");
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
        Assert.Contains("Choose moments", cut.Find(".moment-field").TextContent);
        cut.Find(".moment-field").Click();
        Assert.Contains("Personal best", cut.Find(".moment-list").TextContent);
        Assert.Contains("Add phrase", cut.Find("#phrases-add").TextContent);
    }
}
