using System.Text.Json.Nodes;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>A voice's own phrases and chattiness, kept in its voice.json (S4a3).</summary>
public sealed class CustomPhrasesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pitchief-phrases-" + Guid.NewGuid().ToString("N"));
    private readonly VoiceLibrary _voices;

    public CustomPhrasesTests()
    {
        Directory.CreateDirectory(_root);
        _voices = new VoiceLibrary(Path.Combine(_root, "voices"), Path.Combine(_root, "app-voice"), new ManualTimeProvider(DateTimeOffset.UnixEpoch));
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

    private VoiceInfo Voice()
    {
        var sample = Path.Combine(_root, "sample.wav");
        File.WriteAllBytes(sample, VoicePackFolder.SilentWav());
        return _voices.Add("Ja", sample, consent: true);
    }

    private static CustomPhrase FollowUp(string text, params PhraseMoment[] moments) => new("", text, CustomPhraseKind.FollowUp, moments, "pl");

    private static CustomPhrase Aside(string text) => new("", text, CustomPhraseKind.Aside, [], "pl");

    [Fact]
    public void Old_voice_json_reads_as_no_phrases_and_sometimes()
    {
        var voice = Voice();

        var read = _voices.Find(voice.Id)!;

        Assert.Empty(read.CustomPhrases);
        Assert.Equal(Chattiness.Sometimes, read.Chattiness);
    }

    [Fact]
    public void Saved_phrases_round_trip_with_new_ids()
    {
        var voice = Voice();

        var saved = _voices.SavePhrases(voice.Id, Chattiness.Often, [FollowUp("Pyszności!", PhraseMoment.PersonalBest, PhraseMoment.PositionGained), Aside("A teraz rozmaryn.")]);

        Assert.Equal(["custom/1", "custom/2"], saved.CustomPhrases.Select(p => p.Id));
        var read = _voices.Find(voice.Id)!;
        Assert.Equal(Chattiness.Often, read.Chattiness);
        Assert.Equal("Pyszności!", read.CustomPhrases[0].Text);
        Assert.Equal([PhraseMoment.PersonalBest, PhraseMoment.PositionGained], read.CustomPhrases[0].Moments);
        Assert.Equal(CustomPhraseKind.Aside, read.CustomPhrases[1].Kind);
        Assert.Equal("pl", read.CustomPhrases[1].Language);
        Assert.Contains("\"chattiness\": \"often\"", File.ReadAllText(Path.Combine(_voices.VoiceFolder(voice.Id), VoiceLibrary.VoiceFile)), StringComparison.Ordinal);
    }

    [Fact]
    public void Ids_are_never_reused_after_a_delete()
    {
        var voice = Voice();
        var saved = _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("jeden"), Aside("dwa")]);

        _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [saved.CustomPhrases[0]]);
        var again = _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [saved.CustomPhrases[0], Aside("trzy")]);

        Assert.Equal(["custom/1", "custom/3"], again.CustomPhrases.Select(p => p.Id));
    }

    [Fact]
    public void Deleting_a_phrase_removes_its_recording_and_manifest_entry()
    {
        var voice = Voice();
        var saved = _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("jeden"), Aside("dwa")]);
        foreach (var language in new[] { "pl", "en" })
        {
            var pack = _voices.PackFolder(voice.Id, language);
            Directory.CreateDirectory(pack);
            File.WriteAllBytes(Path.Combine(pack, "custom__1__1.wav"), VoicePackFolder.SilentWav());
            File.WriteAllBytes(Path.Combine(pack, "custom__2__1.wav"), VoicePackFolder.SilentWav());
            File.WriteAllText(Path.Combine(pack, "phrases.json"), """
                { "version": 1, "phrases": [
                  { "id": "custom/1", "text": "jeden", "file": "custom__1__1.wav" },
                  { "id": "custom/2", "text": "dwa", "file": "custom__2__1.wav" } ] }
                """);
        }

        _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [saved.CustomPhrases[0]]);

        foreach (var language in new[] { "pl", "en" })
        {
            var pack = _voices.PackFolder(voice.Id, language);
            Assert.True(File.Exists(Path.Combine(pack, "custom__1__1.wav")));
            Assert.False(File.Exists(Path.Combine(pack, "custom__2__1.wav")));
            var ids = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "phrases.json")))!["phrases"]!.AsArray().Select(p => (string?)p!["id"]);
            Assert.Equal(["custom/1"], ids);
        }
    }

    [Fact]
    public void Text_is_trimmed_and_limited()
    {
        var voice = Voice();

        Assert.Equal("Pyszności!", _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("  Pyszności!  ")]).CustomPhrases[0].Text);
        Assert.Throws<ArgumentException>(() => _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("   ")]));
        Assert.Throws<ArgumentException>(() => _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside(new string('a', VoiceLibrary.MaxPhraseLength + 1))]));
        Assert.Throws<ArgumentException>(() => _voices.SavePhrases(voice.Id, Chattiness.Sometimes,
            Enumerable.Range(0, VoiceLibrary.MaxPhrases + 1).Select(i => Aside($"fraza {i}")).ToList()));
    }

    [Fact]
    public void A_follow_up_needs_a_moment()
    {
        var voice = Voice();

        Assert.Throws<ArgumentException>(() => _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [FollowUp("Pyszności!")]));
    }

    [Fact]
    public void Editing_a_phrase_removes_its_old_recording()
    {
        var voice = Voice();
        var saved = _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("jeden"), Aside("dwa")]);
        var pack = _voices.PackFolder(voice.Id, "pl");
        Directory.CreateDirectory(pack);
        File.WriteAllBytes(Path.Combine(pack, "custom__1__1.wav"), VoicePackFolder.SilentWav());
        File.WriteAllBytes(Path.Combine(pack, "custom__2__1.wav"), VoicePackFolder.SilentWav());
        File.WriteAllText(Path.Combine(pack, "phrases.json"), """
            { "version": 1, "phrases": [
              { "id": "custom/1", "text": "jeden", "file": "custom__1__1.wav" },
              { "id": "custom/2", "text": "dwa", "file": "custom__2__1.wav" } ] }
            """);

        _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [saved.CustomPhrases[0] with { Text = "  jeden i pół " }, saved.CustomPhrases[1] with { Text = " dwa " }]);

        Assert.False(File.Exists(Path.Combine(pack, "custom__1__1.wav")));
        Assert.True(File.Exists(Path.Combine(pack, "custom__2__1.wav")));   // the same text, only spaces around it
        var ids = JsonNode.Parse(File.ReadAllText(Path.Combine(pack, "phrases.json")))!["phrases"]!.AsArray().Select(p => (string?)p!["id"]);
        Assert.Equal(["custom/2"], ids);
    }

    [Fact]
    public void Speed_and_expression_round_trip_and_phrases_saved_before_them_get_the_defaults()
    {
        var voice = Voice();
        _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("szybko") with { Speed = 1.2, Expression = 0.7 }, Aside("zwykle")]);
        var file = Path.Combine(_voices.VoiceFolder(voice.Id), VoiceLibrary.VoiceFile);
        var json = JsonNode.Parse(File.ReadAllText(file))!;
        json["customPhrases"]![1]!.AsObject().Remove("speed");
        json["customPhrases"]![1]!.AsObject().Remove("expression");
        File.WriteAllText(file, json.ToJsonString());

        var read = _voices.Find(voice.Id)!;

        Assert.Equal((1.2, 0.7), (read.CustomPhrases[0].Speed, read.CustomPhrases[0].Expression));
        Assert.Equal((CustomPhrase.DefaultSpeed, CustomPhrase.DefaultExpression), (read.CustomPhrases[1].Speed, read.CustomPhrases[1].Expression));
    }

    [Theory]
    [InlineData(0.7, 0.5, CustomPhrase.MinSpeed, 0.5)]
    [InlineData(1.3, 0.5, CustomPhrase.MaxSpeed, 0.5)]
    [InlineData(double.NaN, 0.5, CustomPhrase.DefaultSpeed, 0.5)]
    [InlineData(1.0, 0.2, 1.0, CustomPhrase.MinExpression)]
    [InlineData(1.0, 1.1, 1.0, CustomPhrase.MaxExpression)]
    [InlineData(1.0, double.NaN, 1.0, CustomPhrase.DefaultExpression)]
    public void Speed_and_expression_out_of_range_are_brought_into_it(double speed, double expression, double savedSpeed, double savedExpression)
    {
        // Clamped, not refused: a phrase saved with the earlier, wider range (expression 1.1) must not block saving the chattiness.
        var voice = Voice();

        var saved = _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("nie") with { Speed = speed, Expression = expression }]).CustomPhrases[0];

        Assert.Equal((savedSpeed, savedExpression), (saved.Speed, saved.Expression));
    }

    [Fact]
    public void Changing_the_speed_or_expression_removes_the_old_recording()
    {
        var voice = Voice();
        var saved = _voices.SavePhrases(voice.Id, Chattiness.Sometimes, [Aside("jeden"), Aside("dwa"), Aside("trzy")]);
        var pack = _voices.PackFolder(voice.Id, "pl");
        Directory.CreateDirectory(pack);
        foreach (var n in new[] { 1, 2, 3 }) File.WriteAllBytes(Path.Combine(pack, $"custom__{n}__1.wav"), VoicePackFolder.SilentWav());

        _voices.SavePhrases(voice.Id, Chattiness.Sometimes,
            [saved.CustomPhrases[0] with { Speed = 1.1 }, saved.CustomPhrases[1] with { Expression = 0.8 }, saved.CustomPhrases[2]]);

        Assert.False(File.Exists(Path.Combine(pack, "custom__1__1.wav")));
        Assert.False(File.Exists(Path.Combine(pack, "custom__2__1.wav")));
        Assert.True(File.Exists(Path.Combine(pack, "custom__3__1.wav")));
    }

    [Fact]
    public void The_built_in_voice_has_no_phrases()
    {
        Assert.Throws<InvalidOperationException>(() => _voices.SavePhrases(VoiceInfo.BuiltInId, Chattiness.Often, [Aside("nie")]));
    }
}
