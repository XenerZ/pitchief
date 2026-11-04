using PitChief.Bridge;
using PitChief.Bridge.State;
using PitChief.Telemetry.Analysis;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Live;
using PitChief.Telemetry.Storage;

namespace PitChief.Tests.Fakes;

/// <summary>A race-state stream the test pushes states into (from any thread, like the bridge's consumer thread).</summary>
public sealed class FakeRaceStateStream : IRaceStateStream
{
    private readonly Lock _gate = new();
    private readonly List<Action<RaceState>> _subscribers = [];
    private volatile RaceState _current = RaceState.Empty;

    public RaceState Current
    {
        get => _current;
        set => _current = value;
    }

    public int SubscriberCount
    {
        get { lock (_gate) return _subscribers.Count; }
    }

    public List<double> SubscribedHz { get; } = [];

    public IDisposable Subscribe(Action<RaceState> onState, double maxHz)
    {
        lock (_gate)
        {
            _subscribers.Add(onState);
            SubscribedHz.Add(maxHz);
        }

        return new Unsubscriber(() =>
        {
            lock (_gate) _subscribers.Remove(onState);
        });
    }

    /// <summary>Sets <see cref="Current"/> and delivers it to every subscriber on the calling thread.</summary>
    public void Publish(RaceState state)
    {
        _current = state;
        Action<RaceState>[] subscribers;
        lock (_gate) subscribers = [.. _subscribers];
        foreach (var subscriber in subscribers) subscriber(state);
    }

    private sealed class Unsubscriber(Action dispose) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) dispose();
        }
    }
}

/// <summary>Telemetry service whose values the test sets; <see cref="Raise"/> fires <see cref="Changed"/>.</summary>
public sealed class FakeTelemetryService : ITelemetryService
{
    private volatile ReferenceChoice _reference = new(ReferenceKind.SessionBest, null);
    private LiveDelta _delta;
    private volatile LapSummary? _summary;

    public FakeTelemetryService() => _delta = new LiveDelta(null, null, _reference);

    public LiveDelta Delta
    {
        get { lock (Calls) return _delta; }
        set { lock (Calls) _delta = value; }
    }

    public LapSummary? LastSummary
    {
        get => _summary;
        set => _summary = value;
    }

    public ReferenceChoice Reference
    {
        get => _reference;
        set => _reference = value;
    }

    private volatile ReferenceLapInfo? _referenceLap;

    public ReferenceLapInfo? ReferenceLap
    {
        get => _referenceLap;
        set => _referenceLap = value;
    }

    /// <summary>When set, <see cref="SetReferenceAsync"/> records the call and fails with it (the choice is not applied).</summary>
    public Exception? FailSetReference { get; set; }

    public List<ReferenceChoice> Calls { get; } = [];

    public int SubscriberCount => Changed?.GetInvocationList().Length ?? 0;

    public event Action? Changed;

    public void Raise() => Changed?.Invoke();

    public Task SetReferenceAsync(ReferenceChoice choice, CancellationToken ct)
    {
        lock (Calls) Calls.Add(choice);
        if (FailSetReference is { } failure) return Task.FromException(failure);
        _reference = choice;
        Raise();
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>In-memory store with only what the live view reads.</summary>
public sealed class FakeTelemetryStore : ITelemetryStore
{
    public Dictionary<long, StoredLap> Laps { get; } = [];

    public Dictionary<long, IReadOnlyList<LapPoint>> Points { get; } = [];

    public List<StoredSession> Sessions { get; } = [];

    public StoredLap? Record { get; set; }

    public string? LastError { get; set; }

    public TelemetryStoreProblem Problem { get; set; }

    public (double? Length, IReadOnlyList<Corner>? Corners) Track { get; set; } = (null, null);

    /// <summary>While true, <see cref="GetSessionsAsync"/> fails like an unavailable database.</summary>
    public bool FailSessionReads { get; set; }

    public Task<long> SaveLapAsync(RecordedLap lap, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<StoredSession>> GetSessionsAsync(CancellationToken ct)
        => FailSessionReads
            ? Task.FromException<IReadOnlyList<StoredSession>>(new InvalidOperationException("database unavailable"))
            : Task.FromResult<IReadOnlyList<StoredSession>>([.. Sessions]);

    /// <summary>While true, <see cref="GetLapsAsync"/> fails like an unavailable database.</summary>
    public bool FailLapReads
    {
        get => Volatile.Read(ref _failLapReads);
        set => Volatile.Write(ref _failLapReads, value);
    }

    private bool _failLapReads;
    private int _lapReads;

    public int LapReads => Volatile.Read(ref _lapReads);

    public Task<IReadOnlyList<StoredLap>> GetLapsAsync(long sessionId, CancellationToken ct)
    {
        Interlocked.Increment(ref _lapReads);
        if (FailLapReads) return Task.FromException<IReadOnlyList<StoredLap>>(new InvalidOperationException("database unavailable"));
        lock (Laps)
            return Task.FromResult<IReadOnlyList<StoredLap>>(
                [.. Laps.Values.Where(l => l.SessionId == sessionId).OrderBy(l => l.Number)]);
    }

    private int _pointReads;

    /// <summary>How many times <see cref="GetPointsAsync"/> ran.</summary>
    public int PointReads => Volatile.Read(ref _pointReads);

    public Task<IReadOnlyList<LapPoint>> GetPointsAsync(long lapId, CancellationToken ct)
    {
        Interlocked.Increment(ref _pointReads);
        return Task.FromResult(Points.TryGetValue(lapId, out var points) ? points : (IReadOnlyList<LapPoint>)[]);
    }

    public Task<StoredLap?> GetLapAsync(long lapId, CancellationToken ct)
        => Task.FromResult(Laps.GetValueOrDefault(lapId));

    public Task<StoredLap?> GetRecordAsync(string game, string track, string car, CancellationToken ct)
        => Task.FromResult(Record);

    public Task<StoredLap?> GetSessionBestAsync(long sessionId, CancellationToken ct)
        => Task.FromResult(Laps.Values
            .Where(l => l.SessionId == sessionId && !l.Pit && !l.Partial)
            .OrderByDescending(l => l.Valid)
            .ThenBy(l => l.LapTimeSeconds)
            .FirstOrDefault());

    public Task<(double? Length, IReadOnlyList<Corner>? Corners)> GetTrackAsync(string game, string track, string car, CancellationToken ct)
        => Task.FromResult(Track);

    public Task SaveTrackAsync(string game, string track, string car, double length, IReadOnlyList<Corner> corners, CancellationToken ct)
        => Task.CompletedTask;

    public Dictionary<(string Game, string Track), PitChief.Telemetry.Track.TrackModel> TrackModels { get; } = [];

    public Task<PitChief.Telemetry.Track.TrackModel?> GetTrackModelAsync(string game, string track, CancellationToken ct)
        => Task.FromResult(TrackModels.TryGetValue((game, track), out var m) ? m : null);

    public Task SaveTrackModelAsync(string game, string track, PitChief.Telemetry.Track.TrackModel model, CancellationToken ct)
    {
        TrackModels[(game, track)] = model;
        return Task.CompletedTask;
    }

    public Task<ReferenceChoice> GetReferenceAsync(string game, string track, string car, CancellationToken ct)
        => Task.FromResult(new ReferenceChoice(ReferenceKind.SessionBest, null));

    public Task SetReferenceAsync(string game, string track, string car, ReferenceChoice choice, CancellationToken ct)
        => Task.CompletedTask;

    /// <summary>Every batch passed to <see cref="SaveFieldLapsAsync"/>, in order.</summary>
    public List<IReadOnlyList<FieldLap>> FieldBatches { get; } = [];

    public TimeSpan? DeletedFieldDataOlderThan { get; private set; }

    /// <summary>When set, <see cref="SaveFieldLapsAsync"/> fails with it.</summary>
    public Func<Exception>? FieldSaveFailure { get; set; }

    public Task SaveFieldLapsAsync(IReadOnlyList<FieldLap> laps, CancellationToken ct)
    {
        if (FieldSaveFailure is { } failure) return Task.FromException(failure());
        lock (FieldBatches) FieldBatches.Add(laps);
        return Task.CompletedTask;
    }

    /// <summary>Rivals <see cref="GetDriversAsync"/> returns, by session id.</summary>
    public Dictionary<long, IReadOnlyList<StoredDriver>> SavedDrivers { get; } = [];

    /// <summary>Laps <see cref="GetFieldLapsAsync"/> returns, by driver id.</summary>
    public Dictionary<long, IReadOnlyList<StoredFieldLap>> SavedFieldLaps { get; } = [];

    public Task<IReadOnlyList<StoredDriver>> GetDriversAsync(long sessionId, CancellationToken ct)
        => Task.FromResult(SavedDrivers.TryGetValue(sessionId, out var d) ? d : (IReadOnlyList<StoredDriver>)[]);

    /// <summary>What <see cref="GetTrackFieldLapsAsync"/> returns.</summary>
    public List<TrackFieldLap> TrackFieldLaps { get; } = [];

    /// <summary>When set, <see cref="GetTrackFieldLapsAsync"/> fails with it.</summary>
    public Func<Exception>? TrackFieldLapsFailure { get; set; }

    public Task<IReadOnlyList<TrackFieldLap>> GetTrackFieldLapsAsync(string game, string track, CancellationToken ct)
        => TrackFieldLapsFailure is { } failure
            ? Task.FromException<IReadOnlyList<TrackFieldLap>>(failure())
            : Task.FromResult<IReadOnlyList<TrackFieldLap>>([.. TrackFieldLaps]);

    public Task<IReadOnlyList<StoredFieldLap>> GetFieldLapsAsync(long driverId, CancellationToken ct)
        => Task.FromResult(SavedFieldLaps.TryGetValue(driverId, out var l) ? l : (IReadOnlyList<StoredFieldLap>)[]);

    /// <summary>Paths <see cref="GetFieldPathAsync"/> returns, by field lap id; reads are counted in <see cref="FieldPathReads"/>.</summary>
    public Dictionary<long, IReadOnlyList<FieldSample>> FieldPaths { get; } = [];

    private int _fieldPathReads;

    public int FieldPathReads => Volatile.Read(ref _fieldPathReads);

    public Task<IReadOnlyList<FieldSample>> GetFieldPathAsync(long fieldLapId, CancellationToken ct)
    {
        Interlocked.Increment(ref _fieldPathReads);
        return Task.FromResult(FieldPaths.TryGetValue(fieldLapId, out var path) ? path : (IReadOnlyList<FieldSample>)[]);
    }

    /// <summary>What <see cref="DeleteFieldDataOlderThanAsync"/> reports as deleted.</summary>
    public int FieldLapsToDelete { get; set; }

    public Task<int> DeleteFieldDataOlderThanAsync(TimeSpan age, CancellationToken ct)
    {
        DeletedFieldDataOlderThan = age;
        return Task.FromResult(FieldLapsToDelete);
    }
}

/// <summary>A field service whose standings the test sets.</summary>
public sealed class FakeFieldService : IFieldService
{
    private volatile StandingsView _current = StandingsView.Empty;

    public StandingsView Current
    {
        get => _current;
        set
        {
            _current = value;
            Changed?.Invoke();
        }
    }

    public event Action? Changed;

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Returns <see cref="Data"/> for every session.</summary>
public sealed class FakeTrackDataService : PitChief.Telemetry.Track.ITrackDataService
{
    public PitChief.Telemetry.Track.TrackData Data { get; set; } = PitChief.Telemetry.Track.TrackData.None;

    public Task<PitChief.Telemetry.Track.TrackData> GetAsync(StoredSession session, double trackLength, CancellationToken ct) => Task.FromResult(Data);
}

/// <summary>Returns <see cref="Result"/> for every session.</summary>
public sealed class FakeIdealLineService : PitChief.Telemetry.Ideal.IIdealLineService
{
    public PitChief.Telemetry.Ideal.IdealResult Result { get; set; } = new(null, PitChief.Telemetry.Ideal.IdealUnavailable.NoEdges);

    public Task<PitChief.Telemetry.Ideal.IdealResult> GetAsync(StoredSession session, double trackLength, CancellationToken ct) => Task.FromResult(Result);
}
