using PitChief.Bridge.State;
using PitChief.Core.Race;
using PitChief.Core.Radio;
using PitChief.Telemetry.Field;

namespace PitChief.Telemetry.Radio;

/// <summary>
/// The race engineer's rules: fuel warnings at <see cref="FuelThresholds"/> laps left (once per stint), the gaps to
/// the cars ahead and behind every <see cref="GapEveryLaps"/> laps or when one changes by more than
/// <see cref="GapChange"/>, a position change once it held for <see cref="PositionHold"/>, a new best lap, the last
/// lap, and flags. Gaps, positions and the start are said only in a race; in the pit lane only fuel is said.
/// </summary>
public sealed class Engineer
{
    public static readonly IReadOnlyList<(double Laps, string Id, RadioPriority Priority)> FuelThresholds =
    [
        (4, PhraseIds.EngFuel4, RadioPriority.Normal),
        (2, PhraseIds.EngFuel2, RadioPriority.Urgent),
        (1, PhraseIds.EngFuel1, RadioPriority.Urgent),
    ];

    public const int GapEveryLaps = 2;
    public const double GapChange = 0.5;
    public static readonly TimeSpan PositionHold = TimeSpan.FromSeconds(3);

    private object? _session;
    private readonly HashSet<double> _fuelSaid = [];
    private double? _minFuel;
    private int? _lastLaps;
    private int _lapsSinceGap;
    private double? _saidAhead;
    private double? _saidBehind;
    private int? _saidPosition;
    private (int Position, DateTimeOffset Since)? _pendingPosition;
    private double? _best;
    private bool _lastLapSaid;
    private bool _greenSaid;
    private RaceFlag? _flag;

    public void Reset()
    {
        _fuelSaid.Clear();
        _minFuel = null;
        _lastLaps = null;
        _lapsSinceGap = 0;
        _saidAhead = _saidBehind = null;
        _saidPosition = null;
        _pendingPosition = null;
        _best = null;
        _lastLapSaid = _greenSaid = false;
        _flag = null;
    }

    public IReadOnlyList<RadioCall> Update(RaceState state, StandingsView standings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(standings);
        if (state.Player is not { } player) return [];
        if (!Equals(state.Session, _session))
        {
            Reset();
            _session = state.Session;
        }

        var calls = new List<RadioCall>();
        void Say(RadioPriority priority, params RadioPart[] parts) => calls.Add(new RadioCall(parts, priority, now));

        Fuel(state.Fuel.LapsOfFuel, Say);

        var race = state.Info?.Kind == SessionKind.Race;
        var talk = player.InPitLane != true;
        var lapDone = player.CompletedLaps is { } laps && _lastLaps is { } before && laps > before;
        _lastLaps = player.CompletedLaps ?? _lastLaps;

        if (lapDone)
        {
            _lapsSinceGap++;
            if (race && talk) Gaps(standings, Say);
            if (race && talk && !_lastLapSaid && state.Info?.TotalLaps is { } total && player.CompletedLaps == total - 1)
            {
                _lastLapSaid = true;
                Say(RadioPriority.Normal, new Phrase(PhraseIds.EngLastLap));
            }
        }

        if (race) Position(player.Position, now, talk, Say);

        if (player.BestLapTime is { } best and > 0)
        {
            if (_best is { } was && best < was - 1e-3 && talk) Say(RadioPriority.Normal, new Phrase(PhraseIds.EngBestLap), new LapTime(best));
            _best = best;
        }

        Flags(state.Info?.Flag, race, talk, Say);
        return calls;
    }

    private void Fuel(double? lapsOfFuel, Action<RadioPriority, RadioPart[]> say)
    {
        if (lapsOfFuel is not { } laps) return;
        // Refuelled (a new stint): one lap more than the lowest of this stint. Games add fuel a little at a time,
        // and a new consumption average can lift the estimate by a fraction of a lap.
        if (_minFuel is { } stintLowest && laps >= stintLowest + 1)
        {
            _fuelSaid.Clear();
            _minFuel = laps;
        }
        else
        {
            _minFuel = Math.Min(laps, _minFuel ?? laps);
        }

        var crossed = FuelThresholds.Where(f => laps <= f.Laps && !_fuelSaid.Contains(f.Laps)).ToList();
        if (crossed.Count == 0) return;
        foreach (var f in FuelThresholds.Where(f => laps <= f.Laps)) _fuelSaid.Add(f.Laps);
        var lowest = crossed[^1];
        say(lowest.Priority, [new Phrase(lowest.Id)]);
    }

    private void Gaps(StandingsView standings, Action<RadioPriority, RadioPart[]> say)
    {
        var gaps = standings.Rows.Where(r => !r.Driver.IsPlayer).Select(r => r.GapToPlayer).OfType<double>().ToList();
        double? ahead = gaps.Where(g => g < 0).Select(g => -g).DefaultIfEmpty(double.NaN).Min();
        double? behind = gaps.Where(g => g > 0).DefaultIfEmpty(double.NaN).Min();
        ahead = double.IsNaN(ahead.Value) ? null : ahead;
        behind = double.IsNaN(behind.Value) ? null : behind;

        var due = _lapsSinceGap >= GapEveryLaps;
        var said = false;
        if (Worth(ahead, _saidAhead, due))
        {
            say(RadioPriority.Normal, [new Phrase(PhraseIds.EngGapAhead), new Seconds(Math.Round(ahead!.Value, 1))]);
            _saidAhead = ahead;
            said = true;
        }

        if (Worth(behind, _saidBehind, due))
        {
            say(RadioPriority.Normal, [new Phrase(PhraseIds.EngGapBehind), new Seconds(Math.Round(behind!.Value, 1))]);
            _saidBehind = behind;
            said = true;
        }

        if (said) _lapsSinceGap = 0;
    }

    private static bool Worth(double? gap, double? said, bool due)
        => gap is { } g && g <= 60 && (due || said is not { } s || Math.Abs(g - s) > GapChange);

    private void Position(int? position, DateTimeOffset now, bool talk, Action<RadioPriority, RadioPart[]> say)
    {
        if (position is not { } p || p <= 0) return;
        if (_saidPosition is null)
        {
            _saidPosition = p; // the first known position is not news
            return;
        }

        if (p == _saidPosition)
        {
            _pendingPosition = null;
            return;
        }

        if (_pendingPosition is not { } pending || pending.Position != p) _pendingPosition = (p, now);
        else if (now - pending.Since >= PositionHold && talk)
        {
            say(RadioPriority.Normal, [new Ordinal(p)]);
            _saidPosition = p;
            _pendingPosition = null;
        }
    }

    private void Flags(RaceFlag? flag, bool race, bool talk, Action<RadioPriority, RadioPart[]> say)
    {
        if (flag is not { } f || f == _flag) return;
        _flag = f;
        if (!talk) return;
        switch (f)
        {
            case RaceFlag.Green when race && !_greenSaid:
                _greenSaid = true;
                say(RadioPriority.Urgent, [new Phrase(PhraseIds.EngGreen)]);
                break;
            case RaceFlag.Yellow:
                say(RadioPriority.Urgent, [new Phrase(PhraseIds.EngYellow)]);
                break;
            case RaceFlag.Blue:
                say(RadioPriority.Urgent, [new Phrase(PhraseIds.EngBlue)]);
                break;
            case RaceFlag.Black:
                say(RadioPriority.Urgent, [new Phrase(PhraseIds.EngBlack)]);
                break;
            case RaceFlag.Chequered:
                say(RadioPriority.Normal, [new Phrase(PhraseIds.EngChequered)]);
                break;
        }
    }
}
