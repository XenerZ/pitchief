using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;

namespace PitChief.Telemetry.Field;

/// <summary>
/// Cuts the field's samples into finished rival laps (the player's are <see cref="Laps.LapRecorder"/>'s). A lap ends when
/// the game's lap count grows by one; its time is the game's <see cref="DriverState.LastLap"/> when that changed during
/// the lap and agrees with the line-to-line clock within <see cref="MaxGameClockGap"/>, else the clock's; its sectors are
/// the game's when they add up to that time within <see cref="SectorTolerance"/>, else the <see cref="SectorClock"/>'s.
/// </summary>
/// <remarks>
/// The lap count and the distance do not reset in the same packet (AC: distance first, LMU: count first, a packet or two
/// apart), so the path is cut where the distance wraps: a count change waits up to <see cref="LineWait"/> for the wrap.
/// Times come from the source's packet time (less jitter than PitChief's receive time). A sample whose position did not
/// change is a repeat of the field (it updates slower than the game data) and is skipped. When the whole field stands
/// still for longer than <see cref="PauseThreshold"/> the game is paused (the source keeps sending packets): that time is
/// taken out of every rival's clock. Speeds from coordinates are averaged over <see cref="SpeedWindow"/>. Also teaches
/// <paramref name="boundaries"/> the sector ends from the player's sector changes.
/// </remarks>
public sealed class FieldRecorder(SectorBoundaries boundaries)
{
    /// <summary>A driver missing from this long from snapshots that do carry the field has left: their lap is dropped.</summary>
    public static readonly TimeSpan AbsenceLimit = TimeSpan.FromSeconds(5);

    /// <summary>How long a lap-count change waits for the distance to wrap before the lap is cut anyway.</summary>
    public static readonly TimeSpan LineWait = TimeSpan.FromSeconds(2);

    /// <summary>How long a finished lap waits for the game's lap time to change before the clock's is used.</summary>
    public static readonly TimeSpan LateLapTime = TimeSpan.FromSeconds(1);

    /// <summary>The whole field not moving for longer than this is a pause, not a slow field update.</summary>
    public static readonly TimeSpan PauseThreshold = TimeSpan.FromSeconds(1);

    /// <summary>Speeds from coordinates are averaged over at least this much (the field's update times are uneven).</summary>
    public static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(0.5);

    public const double MaxGameClockGap = 0.5;
    public const double SectorTolerance = 0.1;
    public const double MinCoverage = 0.8;

    /// <summary>A step forward longer than this share of the track is a jump (teleport, rejoin), not driving.</summary>
    public const double MaxStepShare = 0.15;

    /// <summary>A speed from coordinates above this (m/s) is a jump; the sample gets no speed.</summary>
    public const double MaxSpeedMs = 120;

    private const double MinWrapMetres = 100;

    private readonly SectorClock _clock = new(boundaries);
    private readonly Dictionary<string, Rival> _rivals = [];
    private SessionKey? _session;
    private TimeSpan _paused;
    private DateTimeOffset? _fieldMovedAt;
    private TimeSpan _fieldStep = TimeSpan.FromSeconds(0.1);

    private double? _playerClock;
    private double? _playerDistance;
    private bool _playerMoved;

    private sealed record Sample(DateTimeOffset At, double Distance, double? X, double? Z, double? SpeedMs, bool InPit);

    /// <summary>A finished lap waiting up to <see cref="LateLapTime"/> for the game's lap time (some games update it a packet late).</summary>
    private sealed record Held(int Number, FieldLapFlags Flags, IReadOnlyList<FieldSample> Path, SectorClock.ClockLap? Clock, DateTimeOffset Since, double? LastLapBefore);

    private sealed class Rival
    {
        public int Lap;
        public DateTimeOffset SeenAt;
        public Sample? Last;
        public DriverState? Driver;
        public Held? Pending;

        /// <summary>Recent (time, metres driven by coordinates) for the averaged speed.</summary>
        public readonly Queue<(DateTimeOffset At, double Odometer)> Odometer = new();

        /// <summary>The game's last lap time when this lap began: a lap time is fresh when it differs.</summary>
        public double? LastLapAtStart;

        /// <summary>False when the lap was joined mid-way (first sighting, comeback, lap count jump).</summary>
        public bool StartSeen;
        public bool Jumped;
        public DateTimeOffset LapStart;
        public List<Sample> Path = [];

        /// <summary>Index in <see cref="Path"/> of the first sample after a distance wrap the lap count has not followed yet.</summary>
        public int? WrapAt;

        /// <summary>When the lap count changed while the distance has not wrapped yet.</summary>
        public DateTimeOffset? CountChangedAt;
    }

    public IReadOnlyList<FieldLap> OnSnapshot(SessionKey session, SimSnapshot snapshot)
    {
        if (_session != session)
        {
            if (_session is { } before && (before.Game != session.Game || before.Track != session.Track)) boundaries.Reset();
            Reset();
            _session = session;
        }

        if (snapshot.Player is { } player) boundaries.Observe(player);
        if (!snapshot.FieldKnown) return [];

        var raw = snapshot.PacketTime ?? snapshot.ReceivedAt;
        TrackPause(raw, snapshot.Drivers, snapshot.Player);
        var at = raw - _paused;
        var length = snapshot.Session.TrackLength is > 0 and var l ? l : (double?)null;
        var laps = new List<FieldLap>();
        var present = new HashSet<string>();

        foreach (var d in snapshot.Drivers)
        {
            if (d.IsPlayer || d.Lap is not { } lap || d.LapDistance is not { } distance) continue;
            present.Add(d.Key);
            var sample = new Sample(at, distance, d.X, d.Z, d.SpeedMs, d.InPitLane);

            if (!_rivals.TryGetValue(d.Key, out var r) || lap < r.Lap || lap > r.Lap + 1)
            {
                // New, or the lap count jumped (rejoin, restart): nothing carries over.
                if (r is not null && Resolve(r, r.Driver!, at, force: true) is { } held) laps.Add(held);
                _clock.Forget(d.Key);
                _clock.Observe(d.Key, distance, at, lap, length);
                r = _rivals[d.Key] = new Rival { Lap = lap, LapStart = at, LastLapAtStart = d.LastLap };
                Add(r, sample, length);
            }
            else
            {
                if (Resolve(r, d, at, force: false) is { } late) laps.Add(late);
                if (at > r.Last!.At && !IsRepeat(r.Last, sample))
                {
                    _clock.Observe(d.Key, distance, at, lap, length);
                    if (Step(r, d, sample, lap, length) is { } finished) laps.Add(finished);
                }
            }

            r.SeenAt = snapshot.ReceivedAt;
            r.Driver = d;
        }

        foreach (var key in _rivals.Keys.Where(k => !present.Contains(k) && snapshot.ReceivedAt - _rivals[k].SeenAt > AbsenceLimit).ToList())
        {
            if (Resolve(_rivals[key], _rivals[key].Driver!, at, force: true) is { } held) laps.Add(held);
            _rivals.Remove(key);
            _clock.Forget(key);
        }

        return laps;
    }

    /// <summary>Game pauses taken out of the source's clock so far (see the remarks); subtract it from packet times.</summary>
    public TimeSpan Paused => _paused;

    /// <summary>The sector ends this recorder learns from the player and times rivals with.</summary>
    public SectorBoundaries Boundaries => boundaries;

    /// <summary>Sectors of the lap the rival is on, timed by the sector clock (for games that give none).</summary>
    public SectorTimes CurrentSectors(string driverKey) => _clock.Current(driverKey);

    /// <summary>New session: forget every rival (the sector boundaries are kept unless the track changed).</summary>
    public void Reset()
    {
        _rivals.Clear();
        _clock.Reset();
        _paused = TimeSpan.Zero;
        _fieldMovedAt = null;
        _playerClock = _playerDistance = null;
        _playerMoved = false;
    }

    /// <summary>
    /// A gap in the field's movement longer than <see cref="PauseThreshold"/> during which the player's own lap clock and
    /// distance stood still too is a pause: it is added to the paused time (less one normal update). Without the player's
    /// telemetry nothing counts as a pause (a lone rival standing in its box is not one).
    /// </summary>
    private void TrackPause(DateTimeOffset raw, IReadOnlyList<DriverState> drivers, PlayerTelemetry? player)
    {
        var playerMoved = player is null || player.CurrentLapTime != _playerClock || player.LapDistance != _playerDistance;
        _playerClock = player?.CurrentLapTime;
        _playerDistance = player?.LapDistance;

        var moved = drivers.Any(d => !d.IsPlayer && d.LapDistance is { } distance
            && (!_rivals.TryGetValue(d.Key, out var r) || !IsRepeat(r.Last!, new Sample(raw, distance, d.X, d.Z, null, false))));
        if (!moved)
        {
            _playerMoved |= playerMoved;
            return;
        }

        if (_fieldMovedAt is { } last && raw > last)
        {
            var gap = raw - last;
            if (gap <= PauseThreshold) _fieldStep = gap;
            else if (!_playerMoved) _paused += gap - _fieldStep;
        }
        _fieldMovedAt = raw;
        _playerMoved = false;
    }

    /// <summary>One new sample of a known rival; the finished lap when it ends one.</summary>
    private FieldLap? Step(Rival r, DriverState d, Sample s, int lap, double? length)
    {
        // A wrap far from the line (return to the pits, a reset) is a jump; so is one the lap count never follows.
        var wrapped = IsLine(r.Last!.Distance, s.Distance, length);
        if (!wrapped && IsWrap(r.Last.Distance, s.Distance)) r.Jumped = true;
        var counted = lap == r.Lap + 1;
        if (counted) r.CountChangedAt ??= s.At;
        if (!counted && r.WrapAt is { } stale && s.At - r.Path[stale].At > LineWait)
        {
            r.Jumped = true;
            r.WrapAt = null;
        }

        if (counted && wrapped)
            return Finish(r, d, r.Path.Count, s, length);          // the same packet, or the count waited for the wrap
        if (counted && r.WrapAt is { } wrap && s.At - r.Path[wrap].At <= LineWait)
            return Finish(r, d, wrap, s, length);                  // the distance wrapped first (AC)
        if (counted && s.At - r.CountChangedAt > LineWait)
            return Finish(r, d, r.Path.Count, s, length);          // no wrap seen (distance missing or glitched)

        if (wrapped && !counted) r.WrapAt = r.Path.Count;
        Add(r, s, length);
        return null;
    }

    /// <summary>Ends the lap: <c>Path[..split]</c> is the lap, the rest and <paramref name="s"/> start the next.</summary>
    private FieldLap? Finish(Rival r, DriverState d, int split, Sample s, double? length)
    {
        var earlier = Resolve(r, d, s.At, force: true);   // never more than one lap waits
        var carried = r.Path.GetRange(split, r.Path.Count - split);
        r.Path.RemoveRange(split, r.Path.Count - split);

        // The clock's lap counts only when it ended after this lap began.
        var clock = _clock.LastCompleted(d.Key) is { } c && c.End > r.LapStart ? c : null;

        var nextFirst = carried.FirstOrDefault() ?? s;
        var flags = FieldLapFlags.None;
        if (r.Path.FirstOrDefault()?.InPit == true) flags |= FieldLapFlags.OutLap;
        if (r.Path.LastOrDefault()?.InPit == true || nextFirst.InPit) flags |= FieldLapFlags.InLap;
        if (!r.StartSeen || r.Jumped || (length is { } len && Covered(r.Path, length) / len < MinCoverage)) flags |= FieldLapFlags.Partial;

        var start = r.LapStart;
        r.Pending = new Held(r.Lap, flags,
            [.. r.Path.Select(p => new FieldSample(
                (float)p.Distance, (float)Math.Max(0, (p.At - start).TotalSeconds),
                (float)(p.X ?? double.NaN), (float)(p.Z ?? double.NaN), (float)(p.SpeedMs ?? double.NaN)))],
            clock, s.At, r.LastLapAtStart);

        r.Lap = d.Lap!.Value;
        r.StartSeen = true;
        r.Jumped = false;
        r.WrapAt = null;
        r.CountChangedAt = null;
        r.LapStart = _clock.LapStart(d.Key) is { } line && line > start ? line : nextFirst.At;
        r.Path = carried;
        Add(r, s, length);
        return earlier ?? Resolve(r, d, s.At, force: false);
    }

    /// <summary>
    /// The waiting lap once the game's lap time changed (or <see cref="LateLapTime"/> passed, or <paramref name="force"/>):
    /// the game's time when fresh and close to the clock's, else the clock's; the game's sectors when they add up to it.
    /// </summary>
    private FieldLap? Resolve(Rival r, DriverState d, DateTimeOffset at, bool force)
    {
        if (r.Pending is not { } h) return null;
        var fresh = d.LastLap is > 0 && d.LastLap != h.LastLapBefore;
        if (!fresh && !force && at - h.Since < LateLapTime) return null;

        var clock = h.Clock;
        var time = fresh && (clock is null || Math.Abs(d.LastLap!.Value - clock.LapTimeSeconds) <= MaxGameClockGap)
            ? d.LastLap
            : clock?.LapTimeSeconds;
        var sectors = time is { } t && d.LastSectors.Total is { } total && Math.Abs(total - t) <= SectorTolerance
            ? d.LastSectors
            : clock?.Sectors ?? SectorTimes.Empty;

        r.Pending = null;
        r.LastLapAtStart = d.LastLap;
        return new FieldLap(_session!, d, h.Number, time, sectors, null, h.Flags, h.Path);
    }

    private static void Add(Rival r, Sample s, double? length)
    {
        if (r.Last is { } last)
        {
            if (s.SpeedMs is null) s = s with { SpeedMs = CoordinateSpeed(r, last, s) };
            var step = s.Distance - last.Distance;
            if (length is { } len && step > MaxStepShare * len) r.Jumped = true;
        }

        r.Path.Add(s);
        r.Last = s;
    }

    /// <summary>Speed from coordinates averaged over <see cref="SpeedWindow"/>; null on a jump (which restarts the average) or without coordinates.</summary>
    private static double? CoordinateSpeed(Rival r, Sample last, Sample s)
    {
        var dt = (s.At - last.At).TotalSeconds;
        if (dt <= 0 || s.X is not { } x || s.Z is not { } z || last.X is not { } lx || last.Z is not { } lz)
        {
            r.Odometer.Clear();
            return null;
        }

        var step = Math.Sqrt((x - lx) * (x - lx) + (z - lz) * (z - lz));
        if (step / dt > MaxSpeedMs)
        {
            r.Odometer.Clear();
            return null;
        }

        if (r.Odometer.Count == 0) r.Odometer.Enqueue((last.At, 0));
        var odometer = r.Odometer.Last().Odometer + step;
        r.Odometer.Enqueue((s.At, odometer));
        while (r.Odometer.Count > 2 && r.Odometer.ElementAt(1).At <= s.At - SpeedWindow) r.Odometer.Dequeue();
        var (fromAt, from) = r.Odometer.Peek();
        return (odometer - from) / (s.At - fromAt).TotalSeconds;
    }

    /// <summary>Metres driven along the lap's samples: steps forward that are neither jumps nor the line.</summary>
    private static double Covered(List<Sample> path, double? length)
    {
        if (path.Count == 0) return 0;
        var max = length is { } len ? MaxStepShare * len : double.MaxValue;
        var covered = Math.Min(path[0].Distance, max);
        for (var i = 1; i < path.Count; i++)
        {
            var step = path[i].Distance - path[i - 1].Distance;
            if (step > 0 && step <= max) covered += step;
        }
        if (length is { } total) covered += Math.Clamp(total - path[^1].Distance, 0, max);
        return covered;
    }

    private static bool IsWrap(double before, double after) => after < before / 2 && before - after > MinWrapMetres;

    /// <summary>A wrap from near the end of the lap to near its start (any wrap when the track length is unknown).</summary>
    private static bool IsLine(double before, double after, double? length)
        => IsWrap(before, after) && (length is not { } l || (before >= (1 - MaxStepShare) * l && after <= MaxStepShare * l));

    private static bool IsRepeat(Sample last, Sample s) => last.Distance == s.Distance && last.X == s.X && last.Z == s.Z;
}
