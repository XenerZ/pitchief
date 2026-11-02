using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Core.Race;

namespace PitChief.SimHub;

/// <summary>
/// Polls SimHub's web API: <c>/api/GetGamedata</c> every cycle and, for each new packet, <c>/api/GetLeaderboarddata</c>
/// (the field is only there, step 0). One request at a time; the interval follows the detected data rate
/// (1 / (1.5 × Hz), 20 Hz until known) and is 2 s while SimHub does not answer.
/// </summary>
public sealed class SimHubSource : ISimDataSource
{
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan FormatChangedAfter = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan InitialInterval = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan MaxInterval = TimeSpan.FromMilliseconds(200);

    private readonly HttpClient _http;
    private readonly Func<Uri> _address;
    private readonly IClock _clock;
    private readonly ILogger<SimHubSource> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly SimHubRateDetector _rate = new();
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _linked;
    private Task? _loop;
    private volatile StateBox _state = new(SimSourceState.Unavailable);
    private DateTimeOffset? _unrecognizedSince;
    private long _latencyTicks = -1;

    /// <param name="delay">Waits between polls (test seam; <see cref="Task.Delay(TimeSpan, CancellationToken)"/> by default).</param>
    public SimHubSource(HttpClient http, Func<Uri> address, IClock clock, ILogger<SimHubSource> logger,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _address = address;
        _clock = clock;
        _logger = logger;
        _delay = delay ?? Task.Delay;
    }

    public event Action<SimSnapshot>? Snapshot;

    public event Action? StateChanged;

    public event Action<string, string?, DateTimeOffset>? RawResponse;

    public SimSourceState State => _state.Value;

    public double? UpdateHz => _rate.Hz;

    public TimeSpan? LastLatency => Interlocked.Read(ref _latencyTicks) is >= 0 and var t ? TimeSpan.FromTicks(t) : null;

    /// <summary>The wait before the next poll.</summary>
    internal TimeSpan NextDelay { get; private set; } = InitialInterval;

    public Task StartAsync(CancellationToken ct)
    {
        if (_loop is not null) return Task.CompletedTask;
        _linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        var token = _linked.Token;
        _loop = Task.Run(() => RunAsync(token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_loop is not null) await _loop.ConfigureAwait(false);
        _linked?.Dispose();
        _stop.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "SimHub poll failed unexpectedly");
                NextDelay = RetryInterval;
            }

            try
            {
                await _delay(NextDelay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
        }
    }

    /// <summary>One cycle: game data, then the field when the packet is new.</summary>
    internal async Task PollOnceAsync(CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        if (await GetAsync("api/GetGamedata", ct).ConfigureAwait(false) is not { } gameData)
        {
            NextDelay = RetryInterval;
            SetState(SimSourceState.Unavailable);
            return;
        }

        Interlocked.Exchange(ref _latencyTicks, Stopwatch.GetElapsedTime(started).Ticks);
        NextDelay = _rate.Hz is { } hz and > 0
            ? TimeSpan.FromTicks(Math.Clamp(TimeSpan.FromSeconds(1 / (1.5 * hz)).Ticks, MinInterval.Ticks, MaxInterval.Ticks))
            : InitialInterval;

        var now = _clock.UtcNow;
        var result = SimHubParser.Parse(gameData, null, now);
        if (result.Kind != SimHubParseKind.Unrecognized) _unrecognizedSince = null;

        switch (result.Kind)
        {
            case SimHubParseKind.NoGame:
                SetState(SimSourceState.NoGame);
                return;
            case SimHubParseKind.Unrecognized:
                _unrecognizedSince ??= now;
                if (now - _unrecognizedSince >= FormatChangedAfter) SetState(SimSourceState.FormatChanged);
                return;
        }

        SetState(SimSourceState.Live);
        if (result.Snapshot!.PacketTime is not { } packet || !_rate.Observe(packet)) return;

        var field = await GetAsync("api/GetLeaderboarddata", ct).ConfigureAwait(false);
        var snapshot = field is null ? result.Snapshot : SimHubParser.Parse(gameData, field, now).Snapshot ?? result.Snapshot;
        RawResponse?.Invoke(gameData, field, now);
        Snapshot?.Invoke(snapshot);
    }

    private async Task<string?> GetAsync(string path, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            using var response = await _http.GetAsync(new Uri(_address(), path), timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private void SetState(SimSourceState state)
    {
        if (_state.Value == state) return;
        _state = new StateBox(state);
        _logger.LogInformation("SimHub: {State}", state);
        StateChanged?.Invoke();
    }

    private sealed record StateBox(SimSourceState Value);
}
