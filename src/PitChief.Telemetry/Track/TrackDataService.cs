using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using PitChief.Core;
using PitChief.Telemetry.Comparison;
using PitChief.Telemetry.Field;
using PitChief.Telemetry.Laps;
using PitChief.Telemetry.Storage;

namespace PitChief.Telemetry.Track;

/// <summary>
/// What the map knows about the track besides the two laps: its edges (the game's file, else the corridor learned from
/// laps) and, from the game's file, the AI line. <see cref="EdgesNeedMoreLaps"/>: no edges yet because too few laps.
/// </summary>
public sealed record TrackData(TrackGeometry? Edges, IReadOnlyList<TrackPoint>? AiLine, bool EdgesNeedMoreLaps)
{
    public static TrackData None { get; } = new(null, null, false);
}

public interface ITrackDataService
{
    Task<TrackData> GetAsync(StoredSession session, double trackLength, CancellationToken ct);
}

/// <summary>
/// Track data for a comparison (spec §4.2/§4.3, §4.3a). AC (<c>AssettoCorsa</c>): <c>fast_lane.ai</c> from the AC folder
/// (setting, else Steam), read once per file. Otherwise, or when that file is missing or unreadable: the corridor of the
/// track's laps — the player's (up to <see cref="SessionCap"/> recent sessions × <see cref="PlayerLapCap"/> fastest,
/// not partial, not pit) and the rivals' (up to <see cref="RivalLapCap"/> per driver, not partial, in or out) — saved in
/// the database and rebuilt only when their number changes or the track length differs by more than 1 %. Any failure is
/// logged and gives <see cref="TrackData.None"/>.
/// </summary>
public sealed class TrackDataService(ITelemetryStore store, AppSettingsStore settings, Func<string?> steamPath, ILogger<TrackDataService> logger,
    TimeProvider? time = null) : ITrackDataService
{
    public const string AcGame = "AssettoCorsa";
    public const int SessionCap = 10;
    public const int PlayerLapCap = 20;
    public const int RivalLapCap = 5;

    /// <summary>New laps after which a saved corridor is rebuilt (one more lap in a live session changes little).</summary>
    public const int RebuildAfterLaps = 5;

    private readonly ConcurrentDictionary<string, TrackGeometry?> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<TrackData> GetAsync(StoredSession session, double trackLength, CancellationToken ct)
    {
        try
        {
            if (session.Game == AcGame && GameFile(session.Track) is { } file) return new TrackData(file, file.Line, false);
            return await LearnedAsync(session, trackLength, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "No track data for {Game} {Track}", session.Game, session.Track);
            return TrackData.None;
        }
    }

    private TrackGeometry? GameFile(string trackId)
    {
        var ac = AcFolder.Find(settings.Load().AssettoCorsaFolder, steamPath, Directory.Exists, ReadText);
        if (ac is null) return null;
        var path = AcTrackData.FindFastLane(ac, trackId);
        if (path is null)
        {
            logger.LogInformation("No fast_lane.ai for {Track} under {Folder}", trackId, ac);
            return null;
        }
        return _files.GetOrAdd(path, p => AcTrackData.Read(p, logger));
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<TrackData> LearnedAsync(StoredSession session, double trackLength, CancellationToken ct)
    {
        var sessions = (await store.GetSessionsAsync(ct).ConfigureAwait(false))
            .Where(s => s.Game == session.Game && s.Track == session.Track)
            .OrderByDescending(s => s.LastLapAt).Take(SessionCap).ToList();
        var playerLaps = new List<StoredLap>();
        foreach (var s in sessions)
        {
            var laps = await store.GetLapsAsync(s.Id, ct).ConfigureAwait(false);
            playerLaps.AddRange(laps.Where(l => !l.Partial && !l.Pit).OrderBy(l => l.LapTimeSeconds).Take(PlayerLapCap));
        }
        var rivalLaps = (await store.GetTrackFieldLapsAsync(session.Game, session.Track, ct).ConfigureAwait(false))
            .Where(f => f.Lap.LapTimeSeconds is > 0 && (f.Lap.Flags & (FieldLapFlags.Partial | FieldLapFlags.InLap | FieldLapFlags.OutLap)) == 0)
            .GroupBy(f => f.Driver.Name)
            .SelectMany(g => g.OrderBy(f => f.Lap.LapTimeSeconds).Take(RivalLapCap))
            .ToList();
        var count = playerLaps.Count + rivalLaps.Count;

        var saved = await store.GetTrackModelAsync(session.Game, session.Track, ct).ConfigureAwait(false);
        // A saved corridor serves until RebuildAfterLaps new laps (or fewer laps, or another length): not rebuilt per lap.
        if (saved is not null && count >= saved.LapsUsed && count - saved.LapsUsed < RebuildAfterLaps
            && Math.Abs(saved.Length - trackLength) <= 0.01 * trackLength)
            return new TrackData(saved.Corridor, null, false);
        if (count < TrackModelBuilder.MinLapsForEdges) return new TrackData(null, null, true);

        var lines = new List<IReadOnlyList<LapPoint>>(count);
        foreach (var lap in playerLaps) lines.Add(await store.GetPointsAsync(lap.Id, ct).ConfigureAwait(false));
        foreach (var lap in rivalLaps)
        {
            var path = await store.GetFieldPathAsync(lap.Lap.Id, ct).ConfigureAwait(false);
            if (path.Count >= 2) lines.Add(FieldLapResampler.Resample(path, lap.Lap.LapTimeSeconds!.Value, trackLength));
        }

        if (TrackModelBuilder.Corridor(lines, trackLength) is not { } corridor) return new TrackData(null, null, true);
        await store.SaveTrackModelAsync(session.Game, session.Track, new TrackModel(trackLength, corridor, count, _time.GetUtcNow()), ct)
            .ConfigureAwait(false);
        return new TrackData(corridor, null, false);
    }
}
