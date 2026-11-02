using PitChief.Bridge.Telemetry;
using PitChief.Core.Race;

namespace PitChief.Bridge.State;

/// <summary>
/// Learns fuel consumption per lap from the telemetry stream and estimates the fuel needed to finish.
/// </summary>
/// <remarks>
/// A lap boundary is a change of <see cref="TelemetryFrame.CurrentLap"/> between two usable frames. The consumption of
/// the finished lap is <c>fuel at its start - fuel at its end</c>, where the boundary frame supplies both the end of
/// the old lap and the start of the new one. A lap is counted only when both fuel values are known, it is not the first
/// lap after <see cref="Reset"/> (the lap in progress when observation began is skipped too), no frame of the lap had
/// <see cref="TelemetryFrame.InPitlane"/> set, and the consumption is strictly positive (negative means refuelling,
/// zero is what sims report while stationary or paused). Frames without <c>CurrentLap</c> or <c>FuelLeft</c> are
/// ignored. Not thread-safe: callers must serialise access.
/// </remarks>
public sealed class FuelStrategy
{
    private readonly double _reserveLaps;
    private readonly int _averageOverLaps;
    private readonly Queue<double> _counted = new();

    private int? _lap;
    private double? _lapStartFuel;
    private bool _lapHadPit;
    private bool _firstLapSkipped;

    public FuelStrategy(double reserveLaps = 0.5, int averageOverLaps = 5)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(reserveLaps);
        ArgumentOutOfRangeException.ThrowIfLessThan(averageOverLaps, 1);
        _reserveLaps = reserveLaps;
        _averageOverLaps = averageOverLaps;
    }

    /// <summary>Forgets every sample and the current lap; call when a new session starts.</summary>
    public void Reset()
    {
        _counted.Clear();
        _lap = null;
        _lapStartFuel = null;
        _lapHadPit = false;
        _firstLapSkipped = false;
    }

    /// <summary>Feeds one telemetry frame into the consumption bookkeeping.</summary>
    public void OnFrame(TelemetryFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        OnSample(frame.CurrentLap, frame.FuelLeft, frame.InPitlane == true);
    }

    /// <summary>Feeds one SimHub sample of the player's car into the consumption bookkeeping.</summary>
    public void OnFrame(PlayerTelemetry player)
    {
        ArgumentNullException.ThrowIfNull(player);
        OnSample(player.CurrentLap, player.Fuel, player.InPitLane == true);
    }

    private void OnSample(int? currentLap, double? fuelLeft, bool inPit)
    {
        if (currentLap is not { } lap || fuelLeft is not { } fuel) return;

        if (_lap is null)
        {
            // First usable frame since Reset: the lap in progress, its start fuel is only approximate.
            StartLap(lap, fuel, inPit);
            return;
        }

        if (lap == _lap)
        {
            _lapHadPit |= inPit;
            return;
        }

        // Lap boundary.
        if (!_firstLapSkipped)
        {
            _firstLapSkipped = true;
        }
        else if (!_lapHadPit && _lapStartFuel is { } start)
        {
            var used = start - fuel;
            if (used > 0)
            {
                _counted.Enqueue(used);
                while (_counted.Count > _averageOverLaps) _counted.Dequeue();
            }
        }

        StartLap(lap, fuel, inPit);
    }

    /// <summary>Computes the estimate for <paramref name="current"/> from the consumption learned so far.</summary>
    public FuelEstimate Estimate(TelemetryFrame current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return Estimate(current.FuelLeft,
            LapsToGo(current.SessionNumberOfLaps, current.CompletedLaps, current.SessionTimeRemaining, current.LapTimePrevious));
    }

    /// <summary>Computes the estimate for the player's car from the consumption learned so far.</summary>
    public FuelEstimate Estimate(PlayerTelemetry player, SessionInfo? session)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Estimate(player.Fuel, LapsToGo(session?.TotalLaps, player.CompletedLaps, session?.TimeLeft, player.LastLapTime));
    }

    private FuelEstimate Estimate(double? fuelNow, double? lapsToGo)
    {
        if (fuelNow is not { } fuelLeft) return FuelEstimate.None;

        if (_counted.Count == 0) return new FuelEstimate(fuelLeft, null, null, null, 0);

        var average = _counted.Average();
        var lapsOfFuel = fuelLeft / average;

        double? toFinish = null;
        if (lapsToGo is { } toGo)
            toFinish = Math.Max(0, (toGo + _reserveLaps) * average - fuelLeft);

        return new FuelEstimate(fuelLeft, average, lapsOfFuel, toFinish, _counted.Count);
    }

    private void StartLap(int lap, double fuel, bool inPit)
    {
        _lap = lap;
        _lapStartFuel = fuel;
        _lapHadPit = inPit;
    }

    /// <summary>Laps still to drive: lap race first, otherwise a timed-race estimate; null when unknown.</summary>
    private static double? LapsToGo(int? sessionLaps, int? completedLaps, double? timeRemaining, double? lastLapTime)
    {
        if (sessionLaps is > 0 and var total)
            return completedLaps is { } done ? Math.Max(0, total - done) : null;

        if (timeRemaining is > 0 and var remaining && lastLapTime is > 0 and var lapTime)
            return Math.Ceiling(remaining / lapTime) + 1;

        return null;
    }
}
