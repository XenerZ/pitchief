using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PitChief.Voice;

// Developer tool for PitChief's voice packs.
//
//   PitChief.PhraseGen lists <CrewChief sounds\voice folder>
//     Writes assets/voice/phrases.en.txt (CrewChief's catalogue + number texts) and phrases.pl.txt (the Polish
//     translations of assets/voice/translations.pl.txt + number texts); reports catalogue ids without a translation.
//
//   PitChief.PhraseGen <language> <piper.exe> <voice.onnx> [--rules] [--only id1,id2] [--out <folder>]
//     Generates a pack with Piper from assets/voice/phrases.<language>.txt (every variant of an id); --rules keeps
//     only the ids the radio's rules say (PhraseCatalog). Without --out the pack goes to assets/voice/<language>/.
//     Recordings whose text and voice did not change are kept; every recording is trimmed (WavTrim).

var repo = new DirectoryInfo(Environment.CurrentDirectory);
while (repo is not null && !File.Exists(Path.Combine(repo.FullName, "PitChief.sln"))) repo = repo.Parent;
if (repo is null)
{
    Console.Error.WriteLine("Run it inside the PitChief repository.");
    return 2;
}

var assets = Path.Combine(repo.FullName, "assets", "voice");
if (args is ["lists", var crewChiefVoice])
{
    var catalog = CrewChiefCatalog.Read(crewChiefVoice);
    Write(Path.Combine(assets, "phrases.en.txt"), [.. catalog, .. NumberTexts.For("en")]);

    var translations = PhraseList.Read(Path.Combine(assets, "translations.pl.txt"));
    var numbersPl = NumberTexts.For("pl");
    var covered = translations.Select(t => t.Id).Concat(numbersPl.Select(n => n.Id)).ToHashSet();
    var untranslated = catalog.Select(c => c.Id).Distinct().Where(id => !covered.Contains(id)).ToList();
    var catalogIds = catalog.Select(c => c.Id).ToHashSet();
    Write(Path.Combine(assets, "phrases.pl.txt"), [.. translations.Where(t => catalogIds.Contains(t.Id)), .. numbersPl]);
    Console.WriteLine($"{catalog.Count} English lines ({catalogIds.Count} messages), {untranslated.Count} messages without Polish");
    foreach (var id in untranslated.Take(20)) Console.WriteLine("  untranslated: " + id);
    return 0;
}

if (args.Length < 3)
{
    Console.Error.WriteLine("Usage: PitChief.PhraseGen lists <voice folder> | <language> <piper.exe> <voice.onnx> [--rules] [--only id1,id2] [--out <folder>]");
    return 2;
}

var (language, piper, voice) = (args[0], args[1], args[2]);
string? only = null, outFolder = null;
var rulesOnly = false;
for (var i = 3; i < args.Length; i++)
{
    if (args[i] == "--rules") rulesOnly = true;
    else if (args[i] == "--only" && i + 1 < args.Length) only = args[++i];
    else if (args[i] == "--out" && i + 1 < args.Length) outFolder = args[++i];
}

var list = PhraseList.Read(Path.Combine(assets, $"phrases.{language}.txt"));
var wanted = only?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet()
    ?? (rulesOnly ? PhraseCatalog.RequiredIds().ToHashSet() : null);
if (wanted is not null) list = [.. list.Where(p => wanted.Contains(p.Id))];

var folder = outFolder ?? Path.Combine(assets, language);
Directory.CreateDirectory(folder);
var manifestPath = Path.Combine(folder, PhrasePack.ManifestFile);
var oldHashes = new Dictionary<string, string>();
if (File.Exists(manifestPath) && JsonNode.Parse(File.ReadAllText(manifestPath))?["phrases"] is JsonArray old)
{
    foreach (var p in old)
    {
        if ((string?)p?["file"] is { } f && (string?)p?["hash"] is { } h) oldHashes[f] = h;
    }
}

var voiceName = Path.GetFileNameWithoutExtension(voice);
var phrases = new JsonArray();
var sampleRate = 22050;
var made = 0;
var variants = new Dictionary<string, int>();
foreach (var (id, text) in list)
{
    var variant = variants[id] = variants.GetValueOrDefault(id) + 1;
    var file = PhrasePack.FileName(id, variant);
    var path = Path.Combine(folder, file);
    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text + "\n" + voiceName)));
    if (!(oldHashes.TryGetValue(file, out var was) && was == hash && File.Exists(path)))
    {
        Synthesize(piper, voice, text, path);
        made++;
    }

    // Piper leaves up to half a second of silence around a phrase; trimming twice changes nothing.
    var wav = File.ReadAllBytes(path);
    var trimmed = WavTrim.Trim(wav);
    if (!ReferenceEquals(trimmed, wav)) File.WriteAllBytes(path, trimmed);

    var (rate, ms) = WavInfo(path);
    sampleRate = rate;
    phrases.Add(new JsonObject { ["id"] = id, ["text"] = text, ["file"] = file, ["durationMs"] = ms, ["hash"] = hash });
}

var keep = phrases.Select(p => (string)p!["file"]!).ToHashSet();
foreach (var stale in Directory.GetFiles(folder, "*.wav").Where(f => !keep.Contains(Path.GetFileName(f)))) File.Delete(stale);

var manifest = new JsonObject
{
    ["version"] = 1,
    ["language"] = language,
    ["voice"] = voiceName,
    ["sampleRate"] = sampleRate,
    ["phrases"] = phrases,
};
File.WriteAllText(manifestPath, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"{list.Count} recordings, {made} generated, pack in {folder}");
return 0;

static void Write(string path, IEnumerable<(string Id, string Text)> lines)
    => File.WriteAllLines(path, lines.Select(l => l.Id + "\t" + l.Text), new UTF8Encoding(false));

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
