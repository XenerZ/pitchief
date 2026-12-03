using PitChief.Core.Radio;

namespace PitChief.Voice;

/// <summary>
/// What a chattiness level means: the chance of a follow-up when one of its moments happens, the mean time between
/// asides (null: none), and the shortest time between any two own phrases (spec S4a3 §5).
/// </summary>
public sealed record ChattinessRules(double FollowUpChance, TimeSpan? AsideMean, TimeSpan MinGap)
{
    public static ChattinessRules For(Chattiness level) => level switch
    {
        Chattiness.Rarely => new(0.15, TimeSpan.FromMinutes(6), TimeSpan.FromSeconds(60)),
        Chattiness.Sometimes => new(0.35, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(40)),
        Chattiness.Often => new(0.60, TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(25)),
        _ => new(0, null, TimeSpan.Zero),
    };
}

/// <summary>
/// Decides when the active voice says its own phrases (spec S4a3 §4–5): a follow-up right after the radio said one of
/// its moments, by the level's chance; an aside when its random time has come and the radio is idle and driving calm.
/// Never two own phrases within the level's minimum gap, never the same phrase twice in a row when another fits, only
/// recorded phrases of the radio's language. Thread-safe.
/// </summary>
public sealed class VoicePersonality(Func<double> random, TimeProvider time)
{
    /// <summary>An own phrase not said within this is dropped: a late follow-up reads as nonsense.</summary>
    public static readonly TimeSpan OwnPhraseLife = TimeSpan.FromSeconds(3);

    private readonly Lock _gate = new();
    private IReadOnlyList<CustomPhrase> _phrases = [];
    private ChattinessRules _rules = ChattinessRules.For(Chattiness.Off);
    private string _language = "";
    private Func<string, bool> _recorded = _ => false;
    private DateTimeOffset? _lastOwn;
    private DateTimeOffset? _nextAside;
    private string? _lastFollowUp;
    private string? _lastAside;
    private int? _lastPosition;

    /// <summary>The active voice (null: the built-in one, which has no own phrases), the radio language, and which ids the active pack has.</summary>
    public void Use(VoiceInfo? voice, string language, Func<string, bool> recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        lock (_gate)
        {
            // Called again whenever the pack grows (every 30 s while it generates): the next aside keeps its time
            // unless the level changed.
            var rules = ChattinessRules.For(voice?.Chattiness ?? Chattiness.Off);
            var reschedule = _nextAside is null || rules != _rules;
            _phrases = voice?.CustomPhrases ?? [];
            _rules = rules;
            _language = language;
            _recorded = recorded;
            if (reschedule) _nextAside = NextAside(time.GetUtcNow());
        }
    }

    /// <summary>A follow-up to say after <paramref name="said"/> (which the radio has just said whole), or null.</summary>
    public RadioCall? AfterSaid(RadioCall said)
    {
        ArgumentNullException.ThrowIfNull(said);
        var now = time.GetUtcNow();
        lock (_gate)
        {
            var moments = Moments(said);
            if (moments.Count == 0 || TooSoon(now)) return null;
            var candidates = Usable(CustomPhraseKind.FollowUp).Where(p => p.Moments.Any(moments.Contains)).ToList();
            if (candidates.Count == 0 || random() >= _rules.FollowUpChance) return null;
            var pick = Pick(candidates, _lastFollowUp);
            _lastFollowUp = pick.Id;
            _lastOwn = now;   // the gap starts when a phrase is handed out, so two queued ones cannot play back to back
            return Own(pick, now);
        }
    }

    /// <summary>An aside to say now, or null: its time has not come, the radio is busy, or there is none.</summary>
    public RadioCall? Aside(bool idleAndCalm)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_nextAside is not { } due || now < due || !idleAndCalm || TooSoon(now)) return null;
            _nextAside = NextAside(now);
            var candidates = Usable(CustomPhraseKind.Aside).ToList();
            if (candidates.Count == 0) return null;
            var pick = Pick(candidates, _lastAside);
            _lastAside = pick.Id;
            _lastOwn = now;
            return Own(pick, now);
        }
    }

    /// <summary>The radio finished saying an own phrase: the minimum gap counts from now (it already ran from the hand-out).</summary>
    public void Said(RadioCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (!IsOwn(call)) return;
        lock (_gate) _lastOwn = time.GetUtcNow();
    }

    /// <summary>A call made of one own phrase (resolved in the active voice only, never the built-in one).</summary>
    public static bool IsOwn(RadioCall call) => call is { Parts: [Phrase p] } && p.Id.StartsWith(CustomPhrase.IdPrefix, StringComparison.Ordinal);

    private bool TooSoon(DateTimeOffset now) => _lastOwn is { } last && now - last < _rules.MinGap;

    private IEnumerable<CustomPhrase> Usable(CustomPhraseKind kind)
        => _phrases.Where(p => p.Kind == kind && p.Language == _language && _recorded(p.Id));

    private CustomPhrase Pick(List<CustomPhrase> candidates, string? last)
    {
        var fresh = candidates.Count > 1 ? candidates.Where(p => p.Id != last).ToList() : candidates;
        return fresh[Math.Min(fresh.Count - 1, (int)(random() * fresh.Count))];
    }

    private static RadioCall Own(CustomPhrase phrase, DateTimeOffset now)
        => new([new Phrase(phrase.Id)], RadioPriority.Normal, now) { Life = OwnPhraseLife };

    // Exponential around the level's mean, never shorter than its minimum gap; null when the level has no asides.
    private DateTimeOffset? NextAside(DateTimeOffset now)
    {
        if (_rules.AsideMean is not { } mean) return null;
        var wait = TimeSpan.FromSeconds(-Math.Log(1 - Math.Clamp(random(), 0, 0.999999)) * mean.TotalSeconds);
        return now + (wait > _rules.MinGap ? wait : _rules.MinGap);
    }

    // The moments a said call is (spec §4); a position call is compared with the position said before it.
    private HashSet<PhraseMoment> Moments(RadioCall call)
    {
        var moments = new HashSet<PhraseMoment>();
        foreach (var part in call.Parts)
        {
            switch (part)
            {
                case Phrase { Id: var id } when MomentOf(id) is { } moment:
                    moments.Add(moment);
                    break;
                case Ordinal { Value: var position }:
                    if (_lastPosition is { } before && position != before)
                        moments.Add(position < before ? PhraseMoment.PositionGained : PhraseMoment.PositionLost);
                    _lastPosition = position;
                    break;
            }
        }

        return moments;
    }

    private static PhraseMoment? MomentOf(string id) => id switch
    {
        PhraseIds.EngGreen => PhraseMoment.RaceStart,
        PhraseIds.EngBestLap => PhraseMoment.PersonalBest,
        PhraseIds.EngLastLap => PhraseMoment.LastLap,
        PhraseIds.EngChequered => PhraseMoment.Finish,
        PhraseIds.EngYellow => PhraseMoment.YellowFlag,
        PhraseIds.EngBlue => PhraseMoment.BlueFlag,
        PhraseIds.EngBlack => PhraseMoment.BlackFlag,
        PhraseIds.EngFuel4 or PhraseIds.EngFuel2 or PhraseIds.EngFuel1 => PhraseMoment.LowFuel,
        PhraseIds.SpotClear or PhraseIds.SpotClearLeft or PhraseIds.SpotClearRight => PhraseMoment.ClearAfterFight,
        _ => null,
    };
}
