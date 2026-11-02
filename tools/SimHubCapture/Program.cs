using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Bridge.Recording;

// Step 0 of the SimHub plan: records SimHub's web API to a .pcrec file (one RecordedEvent per line, Kind "simhub").
//   SimHubCapture capture  --url http://127.0.0.1:8888 --seconds 360 --out simhub-ac.pcrec
//   SimHubCapture snapshot --url http://127.0.0.1:8888 --out ac-track.json
//   SimHubCapture prune --in simhub-lmu.pcrec.gz [--field lb.jsonl.gz --field-offset-ms -66404] [--from-s A --to-s B] --out f.pcrec
//     keeps only the fields PitChief reads; --field merges a leaderboard recorded by a separate process (its clock
//     offset: field time - game data time) as "simhub-lb" events after each game-data event.

var options = ParseOptions(args.Skip(1));
var baseUrl = new Uri(options.GetValueOrDefault("url", "http://127.0.0.1:8888").TrimEnd('/') + "/");
using var http = new HttpClient { BaseAddress = baseUrl, Timeout = TimeSpan.FromSeconds(2) };
var invariant = System.Globalization.CultureInfo.InvariantCulture;

switch (args.FirstOrDefault())
{
    case "capture":
        return await CaptureAsync(http, Required(options, "out"), double.Parse(options.GetValueOrDefault("seconds", "360"), invariant));
    case "snapshot":
        return await SnapshotAsync(http, Required(options, "out"));
    case "prune":
        return await PruneAsync(Required(options, "in"), options.GetValueOrDefault("field"),
            long.Parse(options.GetValueOrDefault("field-offset-ms", "0"), invariant),
            double.Parse(options.GetValueOrDefault("from-s", "0"), invariant),
            double.Parse(options.GetValueOrDefault("to-s", "1e9"), invariant),
            options.ContainsKey("player-only"),
            Required(options, "out"));
    default:
        Console.Error.WriteLine("Usage: SimHubCapture capture|snapshot|prune ... (see Program.cs)");
        return 2;
}

static async Task<int> PruneAsync(string inPath, string? fieldPath, long fieldOffsetMs, double fromS, double toS, bool playerOnly, string outPath)
{
    var json = new JsonSerializerOptions(JsonSerializerDefaults.General);
    var events = ReadEvents(inPath, json);
    var field = fieldPath is null ? [] : ReadEvents(fieldPath, json);
    var fieldIndex = 0;
    var start = (long)(fromS * 1000);
    var end = (long)(toS * 1000);

    // .pcrec is always gzip (SessionRecorder/SessionReplayer).
    Stream file = new GZipStream(File.Create(outPath), CompressionLevel.SmallestSize);
    await using var writer = new StreamWriter(file);
    var written = 0;
    foreach (var e in events.Where(e => e.TimeMs >= start && e.TimeMs <= end))
    {
        var t = e.TimeMs - start;
        if (e.Kind == RecordedEvent.SimHubKind)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(new RecordedEvent(t, e.Kind, null, PitChief.SimHub.SimHubPrune.GameData(e.Payload)), json));
            written++;

            // The field event recorded closest before this packet (same clock after the offset).
            while (fieldIndex + 1 < field.Count && field[fieldIndex + 1].TimeMs <= e.TimeMs + fieldOffsetMs) fieldIndex++;
            if (field.Count > 0 && field[fieldIndex].TimeMs <= e.TimeMs + fieldOffsetMs)
                await writer.WriteLineAsync(JsonSerializer.Serialize(new RecordedEvent(t, RecordedEvent.SimHubLeaderboardKind, null, Field(field[fieldIndex].Payload, playerOnly)), json));
        }
        else if (e.Kind == RecordedEvent.SimHubLeaderboardKind)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(new RecordedEvent(t, e.Kind, null, Field(e.Payload, playerOnly)), json));
        }
    }

    Console.WriteLine($"Wrote {written} game-data events to {outPath}");
    return 0;
}

// --player-only keeps just the player's entry of the field (enough for lap fixtures, much smaller).
static string Field(string json, bool playerOnly)
{
    var pruned = PitChief.SimHub.SimHubPrune.Leaderboard(json);
    if (!playerOnly || JsonNode.Parse(pruned) is not JsonObject root || root["Opponents"] is not JsonArray opponents) return pruned;
    foreach (var o in opponents.Where(o => o?["IsPlayer"]?.GetValue<bool>() != true).ToList()) opponents.Remove(o);
    return root.ToJsonString();
}

static List<RecordedEvent> ReadEvents(string path, JsonSerializerOptions json)
{
    using var input = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
    var list = new List<RecordedEvent>();
    while (input.ReadLine() is { } line)
        if (JsonSerializer.Deserialize<RecordedEvent>(line, json) is { } e) list.Add(e);
    return list;
}

static async Task<int> CaptureAsync(HttpClient http, string outPath, double seconds)
{
    var json = new JsonSerializerOptions(JsonSerializerDefaults.General);
    // Only responses with a new PacketTime are kept (the rest are repeats); .pcrec is always gzip.
    Stream file = new GZipStream(File.Create(outPath), CompressionLevel.Optimal);
    await using var writer = new StreamWriter(file);
    long written = 0;
    var started = Stopwatch.StartNew();
    var window = Stopwatch.StartNew();
    int requests = 0, distinct = 0, failures = 0;
    long bytes = 0;
    double latencyMs = 0;
    string? lastPacket = null;

    // Creating <out>.stop ends the capture cleanly (the gzip stream must be closed to be readable).
    var stopFile = outPath + ".stop";
    while (started.Elapsed.TotalSeconds < seconds && !File.Exists(stopFile))
    {
        var sent = started.Elapsed;
        string body;
        try
        {
            body = await http.GetStringAsync("api/GetGamedata");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            failures++;
            await Task.Delay(500);
            continue;
        }

        requests++;
        bytes += body.Length;
        latencyMs += (started.Elapsed - sent).TotalMilliseconds;
        var packet = FindValue(body, "PacketTime");
        if (packet != lastPacket || packet is null)
        {
            distinct++;
            lastPacket = packet;
            written++;
            var at = (long)started.Elapsed.TotalMilliseconds;
            await writer.WriteLineAsync(JsonSerializer.Serialize(new RecordedEvent(at, RecordedEvent.SimHubKind, null, body), json));

            // The field (opponents) is only in the leaderboard endpoint; recorded right after its packet.
            try
            {
                var field = await http.GetStringAsync("api/GetLeaderboarddata");
                await writer.WriteLineAsync(JsonSerializer.Serialize(
                    new RecordedEvent(at, RecordedEvent.SimHubLeaderboardKind, null, field), json));
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                failures++;
            }
        }

        await Task.Delay(5);

        if (window.Elapsed.TotalSeconds >= 5)
        {
            var s = window.Elapsed.TotalSeconds;
            Console.WriteLine($"{started.Elapsed:mm\\:ss}  requests/s {requests / s:0.0}  packets/s {distinct / s:0.0}  " +
                              $"avg size {(requests == 0 ? 0 : bytes / requests / 1024.0):0.0} KB  avg latency {(requests == 0 ? 0 : latencyMs / requests):0.0} ms  failures {failures}  written {written}  PacketTime {lastPacket}");
            requests = distinct = failures = 0;
            bytes = 0;
            latencyMs = 0;
            window.Restart();
        }
    }

    try
    {
        var leaderboard = await http.GetStringAsync("api/GetLeaderboarddata");
        await File.WriteAllTextAsync(outPath.Split(".pcrec")[0] + "-leaderboard.json", Pretty(leaderboard));
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        Console.Error.WriteLine($"Leaderboard not saved: {e.Message}");
    }

    Console.WriteLine($"Saved {outPath}");
    return 0;
}

static async Task<int> SnapshotAsync(HttpClient http, string outPath)
{
    var body = await http.GetStringAsync("api/GetGamedata");
    await File.WriteAllTextAsync(outPath, Pretty(body));
    Console.WriteLine($"Saved {outPath} ({body.Length / 1024.0:0.0} KB)");
    return 0;
}

static string Pretty(string json)
{
    try
    {
        return JsonNode.Parse(json)?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? json;
    }
    catch (JsonException)
    {
        return json;
    }
}

// The first property called `name` at any depth, as raw text (null when absent or not JSON).
static string? FindValue(string json, string name)
{
    try
    {
        using var doc = JsonDocument.Parse(json);
        return Find(doc.RootElement);
    }
    catch (JsonException)
    {
        return null;
    }

    string? Find(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in e.EnumerateObject())
            {
                if (p.NameEquals(name)) return p.Value.GetRawText();
                if (Find(p.Value) is { } found) return found;
            }
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in e.EnumerateArray())
                if (Find(item) is { } found) return found;
        }

        return null;
    }
}

static Dictionary<string, string> ParseOptions(IEnumerable<string> args)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    string? key = null;
    foreach (var a in args)
    {
        if (a.StartsWith("--", StringComparison.Ordinal)) { key = a[2..]; result[key] = ""; }
        else if (key is not null) { result[key] = a; key = null; }
    }

    return result;
}

static string Required(Dictionary<string, string> options, string name)
    => options.TryGetValue(name, out var v) ? v : throw new ArgumentException($"--{name} is required");
