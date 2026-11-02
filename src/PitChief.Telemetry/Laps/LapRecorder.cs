using PitChief.Bridge.Telemetry;

namespace PitChief.Telemetry.Laps;

/// <summary>
/// Collects samples of the lap in progress and emits a <see cref="RecordedLap"/> in the frame where
/// <c>CurrentLap</c> grows by exactly one. Not thread-safe: one consumer.
/// </summary>
/// <param name="knownTrackLength">Track length in metres when known; otherwise the lap maximum distance is used.</param>
/// <param name="discarded">Told why a lap in progress or a finished lap was thrown away (for the log).</param>
public sealed class LapRecorder(Func<double?> knownTrackLength, Action<string>? discarded = null)
{
    private const double MinCoverage = 0.5;
    private const double WrapZone = 0.10;

    private readonly List<LapSample> _samples = [];
    private SessionKey? _session;
    private int? _lap;
    private bool _first;
    private bool _pit;
    private double _lastLapTime;
    private double? _lastLength;
    private bool? _lastValid;

    /// <summary>Forgets the lap in progress; the next lap seen is treated as a partial first lap.</summary>
    public void Reset()
    {
        _samples.Clear();
        _session = null;
        _lap = null;
        _first = false;
        _pit = false;
        _lastLapTime = 0;
        _lastLength = null;
        _lastValid = null;
    }

    public RecordedLap? OnFrame(SessionKey session, TelemetryFrame frame)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(frame);

        if (_session is not null && !SameSession(_session, session))
        {
            Discard($"session changed from {_session} to {session}");
            Reset();
        }
        _session = session;

        if (frame.CurrentLap is not { } lap) return null;

        if (_lap is null)
        {
            Begin(lap, first: true);
            AddSample(frame);
            return null;
        }

        if (lap == _lap)
        {
            if (frame.CurrentLapTime is { } t && t < _lastLapTime - 1)
            {
                // Lap time went backwards inside one lap: session restart or teleport.
                Discard($"lap time went back from {_lastLapTime:F1} s to {t:F1} s on lap {lap}");
                Reset();
                _session = session;
                Begin(lap, first: true);
            }

            AddSample(frame);
            return null;
        }

        if (lap != _lap + 1)
        {
            // Jump: nothing trustworthy about the lap in progress.
            Discard($"lap number jumped from {_lap} to {lap}");
            Reset();
            _session = session;
            Begin(lap, first: true);
            AddSample(frame);
            return null;
        }

        var result = Finish(session, frame, out var carried);
        Begin(lap, first: false);
        _samples.AddRange(carried);
        AddSample(frame);
        return result;
    }

    /// <summary>Same session, except that CrewChief swaps the session-type segment to or from NewSession.</summary>
    private static bool SameSession(SessionKey a, SessionKey b) =>
        a.Equals(b)
        || ((a.IsNewSessionMarker || b.IsNewSessionMarker) && a with { SessionType = b.SessionType } == b);

    private void Begin(int lap, bool first)
    {
        _samples.Clear();
        _lap = lap;
        _first = first;
        _pit = false;
        _lastLapTime = 0;
        _lastValid = null;
    }

    private void AddSample(TelemetryFrame frame)
    {
        if (frame.InPitlane == true) _pit = true;
        if (frame.CurrentLapIsValid is { } isValid) _lastValid = isValid;
        if (frame.DistanceRoundTrack is not { } distance || frame.CurrentLapTime is not { } time) return;

        // Game reset the lap time/lap number before the distance wrapped: a sample right after the change with a
        // distance near the end of the track is still the previous lap.
        if (!_first && (knownTrackLength() ?? _lastLength) is { } len && time < 3 && distance > (1 - WrapZone) * len) return;

        _lastLapTime = time;
        _samples.Add(new LapSample(
            distance, time, frame.SpeedMs, frame.Throttle, frame.Brake, frame.Gear, frame.SteeringAngle,
            frame.WorldPosition_x, frame.WorldPosition_z, frame.InPitlane == true));
    }

    private RecordedLap? Finish(SessionKey session, TelemetryFrame next, out List<LapSample> carried)
    {
        carried = [];
        var number = _lap!.Value;
        var lapTime = next.LapTimePrevious is > 0 ? next.LapTimePrevious.Value : _lastLapTime;
        var samples = _samples.ToList();
        var known = knownTrackLength();

        // Estimate from the raw maximum to find the wrapped samples, then fix the final length.
        var estimate = known is > 0 ? known : samples.Count > 0 ? samples.Max(s => s.Distance) : null;
        if (estimate is > 0)
        {
            // Distance wrapped to the start line shortly before CurrentLap changed: belongs to the next lap.
            var wrapped = samples
                .Where(s => s.Distance < WrapZone * estimate && s.LapTime > (1 - WrapZone) * lapTime)
                .ToList();
            foreach (var s in wrapped)
            {
                samples.Remove(s);
                carried.Add(s with { LapTime = Math.Max(0, s.LapTime - lapTime) });
            }
        }

        var length = known is > 0 ? known : samples.Count > 0 ? samples.Max(s => s.Distance) : null;
        if (length is not > 0 || lapTime <= 0 || samples.Count == 0)
        {
            Discard($"lap {number}: no usable samples ({samples.Count} samples, length {length}, lap time {lapTime:F1} s)");
            return null;
        }
        _lastLength = length;

        var (points, coverage) = LapResampler.Resample(samples, length.Value);
        if (coverage < MinCoverage)
        {
            Discard($"lap {number}: coverage {coverage:P0} below {MinCoverage:P0} ({samples.Count} samples, length {length:F0} m)");
            return null;
        }

        // The partial first lap is flagged as such, not as a pit lap: pit only from real pit-lane data.
        var pit = _pit || samples.Any(s => s.InPit);
        var valid = (_lastValid ?? next.PreviousLapWasValid ?? true) && !_first;
        return new RecordedLap(session, number, lapTime, valid, pit, coverage, length.Value, points, Partial: _first);
    }

    // A reset with nothing collected yet (the first frames of a session) is not worth a log line.
    private void Discard(string reason)
    {
        if (_samples.Count > 0 || _lap is not null) discarded?.Invoke(reason);
    }
}
