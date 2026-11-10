using PitChief.Bridge.State;
using PitChief.Core.Race;
using PitChief.Core.Radio;

namespace PitChief.Telemetry.Radio;

/// <summary>
/// PitChief's own spotter: from the player's and the rivals' X/Z positions (SimHub), who is alongside. Says "lewa" /
/// "prawa" when a car comes alongside ("trzy szeroko" with cars on both sides), "wciąż …" every
/// <see cref="StillEvery"/>, and "czysto" once the side is free for <see cref="ClearHold"/> after an overlap longer than
/// <see cref="MinOverlap"/>. Quiet in the pit lane, below <see cref="MinSpeedKmh"/>, and for <see cref="SessionQuiet"/>
/// after a session starts. Rival positions arrive at ~10 Hz (AC repeats them): a rival is moved on by its speed for
/// at most <see cref="MaxExtrapolation"/>.
/// </summary>
public sealed class Spotter
{
    public const double Radius = 15;
    public const double Alongside = 4.5;
    public const double SideMin = 1;
    public const double SideMax = 6;
    public const double ClearDistance = 5.5;
    public const double MinSpeedKmh = 30;

    /// <summary>A rival slower than this (parked, crawling) is not called while the player drives on.</summary>
    public const double MinRivalSpeed = 3;

    public static readonly TimeSpan ClearHold = TimeSpan.FromSeconds(0.3);
    public static readonly TimeSpan MinOverlap = TimeSpan.FromSeconds(0.5);
    public static readonly TimeSpan StillEvery = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan SessionQuiet = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan MaxExtrapolation = TimeSpan.FromSeconds(0.3);

    /// <summary>A rival whose position has not changed for this long has stopped (crash, spin): no speed, no extrapolation.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(0.5);

    /// <summary>A position change implying more than this is a jump (reset to the box), not driving.</summary>
    public const double MaxRivalSpeed = 120;

    private readonly MotionTracker _motion = new();
    private readonly Dictionary<string, RivalTrack> _rivals = [];
    private readonly Side _left = new(PhraseIds.SpotLeft, PhraseIds.SpotStill, PhraseIds.SpotClearLeft);
    private readonly Side _right = new(PhraseIds.SpotRight, PhraseIds.SpotStill, PhraseIds.SpotClearRight);
    private DateTimeOffset? _sessionStart;
    private object? _session;

    /// <summary>
    /// How far (dx, dz) lies to the right of the heading (hx, hz), in metres; negative = to the left. In SimHub's X/Z
    /// the right of a heading is (−hz, hx), in AC and in LMU alike: checked on recorded laps (Monza turns right, COTA
    /// left — SpotterSideTests) after the first in-game test heard "left" for a car on the right.
    /// </summary>
    public static double RightOf(double hx, double hz, double dx, double dz) => dz * hx - dx * hz;

    public void Reset()
    {
        _motion.Reset();
        _rivals.Clear();
        _left.Reset();
        _right.Reset();
        _sessionStart = null;
    }

    public IReadOnlyList<RadioCall> Update(RaceState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Snapshot is not { } snapshot || state.Player is not { X: { } px, Z: { } pz } player) return [];
        var now = snapshot.PacketTime ?? snapshot.ReceivedAt;

        if (!Equals(state.Session, _session))
        {
            Reset();
            _session = state.Session;
        }

        _sessionStart ??= now;
        TrackRivals(state.Drivers, now);

        var speed = player.SpeedMs ?? 0;
        if (_motion.Update(px, pz, speed, now) is not { } motion) return [];
        if (motion.Teleported)
        {
            _left.Reset();
            _right.Reset();
            return [];
        }

        if (player.InPitLane == true || speed * 3.6 < MinSpeedKmh || now - _sessionStart < SessionQuiet)
        {
            _left.Reset();
            _right.Reset();
            return [];
        }

        bool leftStart = false, rightStart = false, leftHold = false, rightHold = false;
        foreach (var rival in state.Drivers)
        {
            if (rival.IsPlayer || rival.InPitLane || rival.Retired || rival.Finished || !rival.Connected) continue;
            if (!_rivals.TryGetValue(rival.Key, out var track)) continue;
            // The game's own speed wins (LMU gives one); else the measured one while the position keeps changing.
            var stale = now - track.Changed > StaleAfter;
            if ((rival.SpeedMs ?? (stale ? 0 : track.Speed ?? 0)) < MinRivalSpeed) continue;

            var ahead = stale ? 0 : Math.Min((now - track.Changed).TotalSeconds, MaxExtrapolation.TotalSeconds);
            var dx = track.X + track.Vx * ahead - px;
            var dz = track.Z + track.Vz * ahead - pz;
            if (dx * dx + dz * dz > Radius * Radius) continue;

            var along = dx * motion.HeadingX + dz * motion.HeadingZ;
            var side = RightOf(motion.HeadingX, motion.HeadingZ, dx, dz);
            if (Math.Abs(side) is < SideMin or > SideMax) continue;

            var start = Math.Abs(along) < Alongside;
            var hold = Math.Abs(along) < ClearDistance;
            if (side < 0)
            {
                leftStart |= start;
                leftHold |= hold;
            }
            else
            {
                rightStart |= start;
                rightHold |= hold;
            }
        }

        return Decide(now, leftStart, leftHold, rightStart, rightHold);
    }

    private RadioCall[] Decide(DateTimeOffset now, bool leftStart, bool leftHold, bool rightStart, bool rightHold)
    {
        var said = new List<string>();
        var newLeft = !_left.Active && leftStart;
        var newRight = !_right.Active && rightStart;
        if (newLeft) _left.Begin(now);
        if (newRight) _right.Begin(now);
        if (newLeft || newRight)
            said.Add(_left.Active && _right.Active ? PhraseIds.SpotThreeWide : newLeft ? _left.Call : _right.Call);

        var leftCleared = _left.Follow(now, leftHold, newLeft, said);
        var rightCleared = _right.Follow(now, rightHold, newRight, said);
        if (leftCleared && rightCleared) said.Add(PhraseIds.SpotClear);
        else if (leftCleared) said.Add(_left.Clear);
        else if (rightCleared) said.Add(_right.Clear);

        return [.. said.Select(id => new RadioCall([new Phrase(id)], RadioPriority.Spotter, now))];
    }

    // A rival's speed comes only from changes of its position: a repeated position (AC's leaderboard) changes nothing.
    private void TrackRivals(IReadOnlyList<DriverState> drivers, DateTimeOffset now)
    {
        foreach (var d in drivers)
        {
            if (d.IsPlayer || d.X is not { } x || d.Z is not { } z) continue;
            if (!_rivals.TryGetValue(d.Key, out var track))
            {
                _rivals[d.Key] = new RivalTrack { X = x, Z = z, Changed = now };
                continue;
            }

            if (x == track.X && z == track.Z) continue;
            var dt = (now - track.Changed).TotalSeconds;
            var implied = dt > 0 ? Math.Sqrt((x - track.X) * (x - track.X) + (z - track.Z) * (z - track.Z)) / dt : double.PositiveInfinity;
            if (dt is > 0.01 and < 1 && implied <= MaxRivalSpeed)
            {
                track.Vx = (x - track.X) / dt;
                track.Vz = (z - track.Z) / dt;
                track.Speed = implied;
            }
            else
            {
                (track.Vx, track.Vz, track.Speed) = (0, 0, null);
            }

            (track.X, track.Z, track.Changed) = (x, z, now);
        }
    }

    private sealed class RivalTrack
    {
        public double X;
        public double Z;
        public double Vx;
        public double Vz;
        public double? Speed;
        public DateTimeOffset Changed;
    }

    private sealed class Side(string call, string still, string clear)
    {
        public string Call { get; } = call;
        public string Clear { get; } = clear;
        public bool Active { get; private set; }

        private DateTimeOffset _since;
        private DateTimeOffset _lastSaid;
        private DateTimeOffset? _freeSince;

        public void Reset()
        {
            Active = false;
            _freeSince = null;
        }

        public void Begin(DateTimeOffset now)
        {
            Active = true;
            _since = _lastSaid = now;
            _freeSince = null;
        }

        /// <summary>Repeats "wciąż …" into <paramref name="said"/>; true when the side just became clear after a real overlap.</summary>
        public bool Follow(DateTimeOffset now, bool hold, bool justBegun, List<string> said)
        {
            if (!Active || justBegun) return false;
            if (hold)
            {
                _freeSince = null;
                if (now - _lastSaid >= StillEvery)
                {
                    said.Add(still);
                    _lastSaid = now;
                }

                return false;
            }

            _freeSince ??= now;
            if (now - _freeSince < ClearHold) return false;
            Active = false;
            return _freeSince - _since > MinOverlap;
        }
    }
}
