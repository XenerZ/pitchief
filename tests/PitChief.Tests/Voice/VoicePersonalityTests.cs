using PitChief.Core.Radio;
using PitChief.Tests.TestSupport;
using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>When a voice says its own phrases: follow-ups after moments, asides in quiet moments (S4a3 §4–5).</summary>
public sealed class VoicePersonalityTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private readonly ManualTimeProvider _time = new(T0);
    private double _random;
    private readonly HashSet<string> _recorded = [];

    private VoicePersonality Personality(Chattiness level, params CustomPhrase[] phrases)
    {
        var personality = new VoicePersonality(() => _random, _time);
        var voice = new VoiceInfo("ja-1a2b", "Ja", "chatterbox", T0, true, "sample.wav") { Chattiness = level, CustomPhrases = phrases };
        foreach (var p in phrases) _recorded.Add(p.Id);
        personality.Use(voice, "pl", id => _recorded.Contains(id));
        return personality;
    }

    private static CustomPhrase FollowUp(int n, params PhraseMoment[] moments) => new($"custom/{n}", $"f{n}", CustomPhraseKind.FollowUp, moments, "pl");

    private static CustomPhrase Aside(int n, string language = "pl") => new($"custom/{n}", $"a{n}", CustomPhraseKind.Aside, [], language);

    private RadioCall Call(params RadioPart[] parts) => new(parts, RadioPriority.Normal, _time.Now);

    private RadioCall Said(string id) => Call(new Phrase(id));

    private static string? IdOf(RadioCall? call) => call?.Parts is [Phrase p] ? p.Id : null;

    public static TheoryData<string, PhraseMoment> MomentCalls => new()
    {
        { PhraseIds.EngGreen, PhraseMoment.RaceStart },
        { PhraseIds.EngBestLap, PhraseMoment.PersonalBest },
        { PhraseIds.EngLastLap, PhraseMoment.LastLap },
        { PhraseIds.EngChequered, PhraseMoment.Finish },
        { PhraseIds.EngYellow, PhraseMoment.YellowFlag },
        { PhraseIds.EngBlue, PhraseMoment.BlueFlag },
        { PhraseIds.EngBlack, PhraseMoment.BlackFlag },
        { PhraseIds.EngFuel4, PhraseMoment.LowFuel },
        { PhraseIds.EngFuel2, PhraseMoment.LowFuel },
        { PhraseIds.EngFuel1, PhraseMoment.LowFuel },
        { PhraseIds.SpotClear, PhraseMoment.ClearAfterFight },
        { PhraseIds.SpotClearLeft, PhraseMoment.ClearAfterFight },
        { PhraseIds.SpotClearRight, PhraseMoment.ClearAfterFight },
    };

    [Theory]
    [MemberData(nameof(MomentCalls))]
    public void Each_moment_maps_from_its_call(string callId, PhraseMoment moment)
    {
        var personality = Personality(Chattiness.Often, FollowUp(1, moment));

        Assert.Equal("custom/1", IdOf(personality.AfterSaid(Said(callId))));
        Assert.Null(IdOf(Personality(Chattiness.Often, FollowUp(1, moment)).AfterSaid(Said(PhraseIds.SpotLeft))));
    }

    [Fact]
    public void A_follow_up_comes_with_the_levels_chance()
    {
        _random = 0.34;
        Assert.NotNull(Personality(Chattiness.Sometimes, FollowUp(1, PhraseMoment.PersonalBest)).AfterSaid(Said(PhraseIds.EngBestLap)));
        _random = 0.36;
        Assert.Null(Personality(Chattiness.Sometimes, FollowUp(1, PhraseMoment.PersonalBest)).AfterSaid(Said(PhraseIds.EngBestLap)));
        _random = 0.14;
        Assert.NotNull(Personality(Chattiness.Rarely, FollowUp(1, PhraseMoment.PersonalBest)).AfterSaid(Said(PhraseIds.EngBestLap)));
        _random = 0.59;
        Assert.NotNull(Personality(Chattiness.Often, FollowUp(1, PhraseMoment.PersonalBest)).AfterSaid(Said(PhraseIds.EngBestLap)));
    }

    [Fact]
    public void Off_says_nothing()
    {
        var personality = Personality(Chattiness.Off, FollowUp(1, PhraseMoment.PersonalBest), Aside(2));
        _time.Advance(TimeSpan.FromHours(1));

        Assert.Null(personality.AfterSaid(Said(PhraseIds.EngBestLap)));
        Assert.Null(personality.Aside(idleAndCalm: true));
    }

    [Fact]
    public void The_same_phrase_is_not_picked_twice_in_a_row()
    {
        var personality = Personality(Chattiness.Often, FollowUp(1, PhraseMoment.PersonalBest), FollowUp(2, PhraseMoment.PersonalBest));
        var picks = new List<string?>();
        for (var i = 0; i < 4; i++)
        {
            var call = personality.AfterSaid(Said(PhraseIds.EngBestLap));
            picks.Add(IdOf(call));
            personality.Said(call!);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(["custom/1", "custom/2", "custom/1", "custom/2"], picks);
    }

    [Fact]
    public void A_handed_out_phrase_reserves_the_gap_before_it_is_said()
    {
        // Review I2: two follow-ups queued back to back used to play one after the other.
        var personality = Personality(Chattiness.Often, FollowUp(1, PhraseMoment.Finish), FollowUp(2, PhraseMoment.PersonalBest));

        Assert.NotNull(personality.AfterSaid(Said(PhraseIds.EngChequered)));
        Assert.Null(personality.AfterSaid(Said(PhraseIds.EngBestLap)));
    }

    [Fact]
    public void No_follow_up_within_the_minimum_gap()
    {
        var personality = Personality(Chattiness.Often, FollowUp(1, PhraseMoment.PersonalBest));
        personality.Said(personality.AfterSaid(Said(PhraseIds.EngBestLap))!);

        _time.Advance(TimeSpan.FromSeconds(24));
        Assert.Null(personality.AfterSaid(Said(PhraseIds.EngBestLap)));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.NotNull(personality.AfterSaid(Said(PhraseIds.EngBestLap)));
    }

    [Fact]
    public void Position_gained_and_lost_compare_with_the_last_said_position()
    {
        var personality = Personality(Chattiness.Often, FollowUp(1, PhraseMoment.PositionGained), FollowUp(2, PhraseMoment.PositionLost));

        Assert.Null(personality.AfterSaid(Call(new Ordinal(5))));   // the first position is no news
        Assert.Equal("custom/1", IdOf(personality.AfterSaid(Call(new Ordinal(4)))));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("custom/2", IdOf(personality.AfterSaid(Call(new Ordinal(6)))));
    }

    [Fact]
    public void The_first_position_is_no_news()
    {
        var personality = Personality(Chattiness.Often, FollowUp(1, PhraseMoment.PositionGained, PhraseMoment.PositionLost));

        Assert.Null(personality.AfterSaid(Call(new Ordinal(1))));
    }

    [Fact]
    public void Asides_wait_for_their_time_and_for_calm()
    {
        _random = 0.5;   // exponential draw: ln 2 × 90 s ≈ 62 s, above the 25 s minimum gap at Often
        var personality = Personality(Chattiness.Often, Aside(1));

        Assert.Null(personality.Aside(idleAndCalm: true));
        _time.Advance(TimeSpan.FromSeconds(61));
        Assert.Null(personality.Aside(idleAndCalm: true));
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(personality.Aside(idleAndCalm: false));
        var aside = personality.Aside(idleAndCalm: true);

        Assert.Equal("custom/1", IdOf(aside));
        Assert.Equal(VoicePersonality.OwnPhraseLife, aside!.Life);
        personality.Said(aside);
        Assert.Null(personality.Aside(idleAndCalm: true));
    }

    [Fact]
    public void Only_recorded_phrases_of_the_language_are_said()
    {
        var personality = Personality(Chattiness.Often, FollowUp(1, PhraseMoment.PersonalBest), Aside(2, "en"));
        _recorded.Remove("custom/1");
        _time.Advance(TimeSpan.FromHours(1));

        Assert.Null(personality.AfterSaid(Said(PhraseIds.EngBestLap)));
        Assert.Null(personality.Aside(idleAndCalm: true));
    }

    [Fact]
    public void The_built_in_voice_has_no_personality()
    {
        var personality = new VoicePersonality(() => 0, _time);
        personality.Use(null, "pl", _ => true);
        _time.Advance(TimeSpan.FromHours(1));

        Assert.Null(personality.AfterSaid(Said(PhraseIds.EngBestLap)));
        Assert.Null(personality.Aside(idleAndCalm: true));
    }

    [Fact]
    public void A_follow_up_lives_three_seconds()
    {
        var call = Personality(Chattiness.Often, FollowUp(1, PhraseMoment.Finish)).AfterSaid(Said(PhraseIds.EngChequered));

        Assert.Equal(RadioPriority.Normal, call!.Priority);
        Assert.Equal(TimeSpan.FromSeconds(3), call.Life);
        Assert.Equal(_time.Now, call.At);
        Assert.Equal(TimeSpan.FromSeconds(3), VoicePersonality.OwnPhraseLife);
    }

    [Fact]
    public void The_chattiness_table()
    {
        Assert.Equal(new ChattinessRules(0, null, TimeSpan.Zero), ChattinessRules.For(Chattiness.Off));
        Assert.Equal(new ChattinessRules(0.15, TimeSpan.FromMinutes(6), TimeSpan.FromSeconds(60)), ChattinessRules.For(Chattiness.Rarely));
        Assert.Equal(new ChattinessRules(0.35, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(40)), ChattinessRules.For(Chattiness.Sometimes));
        Assert.Equal(new ChattinessRules(0.60, TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(25)), ChattinessRules.For(Chattiness.Often));
    }

    [Fact]
    public void The_next_aside_keeps_its_time_when_the_pack_grows()
    {
        // RadioService calls Use again every time the pack grows (every 30 s while it generates).
        _random = 0.5;
        var voice = new VoiceInfo("ja-1a2b", "Ja", "chatterbox", T0, true, "sample.wav") { Chattiness = Chattiness.Often, CustomPhrases = [Aside(1)] };
        _recorded.Add("custom/1");
        var personality = new VoicePersonality(() => _random, _time);
        personality.Use(voice, "pl", id => _recorded.Contains(id));
        _time.Advance(TimeSpan.FromSeconds(40));
        personality.Use(voice, "pl", id => _recorded.Contains(id));
        _time.Advance(TimeSpan.FromSeconds(23));

        Assert.NotNull(personality.Aside(idleAndCalm: true));
    }
}
