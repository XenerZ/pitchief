using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Bridge.Recording;

// Step 0 of the SimHub plan: records SimHub's web API to a .pcrec file (one RecordedEvent per line, Kind "simhub").
//   SimHubCapture capture  --url http://127.0.0.1:8888 --seconds 360 --out simhub-ac.pcrec
//   SimHubCapture snapshot --url http://127.0.0.1:8888 --out ac-track.json

var options = ParseOptions(args.Skip(1));
var baseUrl = new Uri(options.GetValueOrDefault("url", "http://127.0.0.1:8888").TrimEnd('/') + "/");
using var http = new HttpClient { BaseAddress = baseUrl, Timeout = TimeSpan.FromSeconds(2) };

switch (args.FirstOrDefault())
{
    case "capture":
        return await CaptureAsync(http, Required(options, "out"), double.Parse(options.GetValueOrDefault("seconds", "360"), System.Globalization.CultureInfo.InvariantCulture));
    case "snapshot":
        return await SnapshotAsync(http, Required(options, "out"));
    default:
        Console.Error.WriteLine("Usage: SimHubCapture capture|snapshot --url <simhub> --out <file> [--seconds N]");
        return 2;
}

static async Task<int> CaptureAsync(HttpClient http, string outPath, double seconds)
{
    var json = new JsonSerializerOptions(JsonSerializerDefaults.General);
    // Only responses with a new PacketTime are kept (the rest are repeats), gzipped when the name ends with .gz.
    Stream file = File.Create(outPath);
    if (outPath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) file = new GZipStream(file, CompressionLevel.Optimal);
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
        if (a.StartsWith("--", StringComparison.Ordinal)) key = a[2..];
        else if (key is not null) { result[key] = a; key = null; }
    }

    return result;
}

static string Required(Dictionary<string, string> options, string name)
    => options.TryGetValue(name, out var v) ? v : throw new ArgumentException($"--{name} is required");
