using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Voice;

// Developer tool: generates a voice pack (WAV files + phrases.json) from assets/voice/phrases.<language>.txt with Piper.
// Usage: PitChief.PhraseGen <language> <piper.exe> <voice.onnx> [--only id1,id2] [--out <folder>]
// Without --out the pack goes to assets/voice/<language>/. Phrases whose text and voice did not change are kept.

if (args.Length < 3)
{
    Console.Error.WriteLine("Usage: PitChief.PhraseGen <language> <piper.exe> <voice.onnx> [--only id1,id2] [--out <folder>]");
    return 2;
}

var (language, piper, voice) = (args[0], args[1], args[2]);
string? only = null, outFolder = null;
for (var i = 3; i + 1 < args.Length; i += 2)
{
    if (args[i] == "--only") only = args[i + 1];
    else if (args[i] == "--out") outFolder = args[i + 1];
}

var repo = new DirectoryInfo(Environment.CurrentDirectory);
while (repo is not null && !File.Exists(Path.Combine(repo.FullName, "PitChief.sln"))) repo = repo.Parent;
if (repo is null)
{
    Console.Error.WriteLine("Run it inside the PitChief repository.");
    return 2;
}

var list = PhraseList.Read(Path.Combine(repo.FullName, "assets", "voice", $"phrases.{language}.txt"));
var wanted = only?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
if (wanted is not null) list = [.. list.Where(p => wanted.Contains(p.Id))];

var folder = outFolder ?? Path.Combine(repo.FullName, "assets", "voice", language);
Directory.CreateDirectory(folder);
var manifestPath = Path.Combine(folder, PhrasePack.ManifestFile);
var oldHashes = new Dictionary<string, string>();
if (File.Exists(manifestPath) && JsonNode.Parse(File.ReadAllText(manifestPath))?["phrases"] is JsonArray old)
{
    foreach (var p in old)
    {
        if ((string?)p?["id"] is { } id && (string?)p?["hash"] is { } h) oldHashes[id] = h;
    }
}

var voiceName = Path.GetFileNameWithoutExtension(voice);
var phrases = new JsonArray();
var sampleRate = 22050;
var made = 0;
foreach (var (id, text) in list)
{
    var file = id + ".wav";
    var path = Path.Combine(folder, file);
    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text + "\n" + voiceName)));
    if (!(oldHashes.TryGetValue(id, out var was) && was == hash && File.Exists(path)))
    {
        Synthesize(piper, voice, text, path);
        made++;
    }

    var (rate, ms) = WavInfo(path);
    sampleRate = rate;
    phrases.Add(new JsonObject { ["id"] = id, ["text"] = text, ["file"] = file, ["durationMs"] = ms, ["hash"] = hash });
}

var manifest = new JsonObject
{
    ["version"] = 1,
    ["language"] = language,
    ["voice"] = voiceName,
    ["sampleRate"] = sampleRate,
    ["phrases"] = phrases,
};
File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{list.Count} phrases, {made} generated, pack in {folder}");
return 0;

static void Synthesize(string piper, string voice, string text, string output)
{
    var start = new ProcessStartInfo(piper)
    {
        RedirectStandardInput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
        StandardInputEncoding = new UTF8Encoding(false),
    };
    start.ArgumentList.Add("--model");
    start.ArgumentList.Add(voice);
    start.ArgumentList.Add("--output_file");
    start.ArgumentList.Add(output);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("Piper did not start");
    process.StandardInput.WriteLine(text);
    process.StandardInput.Close();
    var errors = process.StandardError.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0 || !File.Exists(output))
        throw new InvalidOperationException($"Piper failed for \"{text}\": {errors}");
}

// Sample rate and length from a PCM WAV header.
static (int Rate, int Ms) WavInfo(string path)
{
    using var reader = new BinaryReader(File.OpenRead(path));
    reader.BaseStream.Seek(24, SeekOrigin.Begin);
    var rate = reader.ReadInt32();
    var byteRate = reader.ReadInt32();
    var dataBytes = reader.BaseStream.Length - 44;
    return (rate, byteRate > 0 ? (int)(dataBytes * 1000 / byteRate) : 0);
}
