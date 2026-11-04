using System.Text.Json;
using PitChief.Voice;

namespace PitChief.Tests.TestSupport;

/// <summary>
/// A voice pack in a temporary folder: a manifest and silent WAV files (a 44-byte header), <paramref name="variants"/>
/// recordings per id, the ones of <paramref name="missingFiles"/> ids (or <c>id#n</c> variants) left out.
/// </summary>
public sealed class VoicePackFolder : IDisposable
{
    public VoicePackFolder(IEnumerable<string> ids, IEnumerable<string>? missingFiles = null, string language = "pl", int variants = 1)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pitchief-voice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
        var missing = new HashSet<string>(missingFiles ?? []);
        var phrases = ids.SelectMany(id => Enumerable.Range(1, variants).Select(n => new { id, variant = n, text = id, file = PhrasePack.FileName(id, n), durationMs = 300, hash = "x" })).ToList();
        foreach (var p in phrases.Where(p => !missing.Contains(p.id) && !missing.Contains($"{p.id}#{p.variant}")))
            File.WriteAllBytes(System.IO.Path.Combine(Path, p.file), SilentWav());
        File.WriteAllText(System.IO.Path.Combine(Path, "phrases.json"), JsonSerializer.Serialize(new
        {
            version = 1,
            language,
            voice = "test",
            sampleRate = 22050,
            phrases,
        }));
    }

    public string Path { get; }

    /// <summary>A WAV header for zero samples, mono 16-bit 22 050 Hz.</summary>
    public static byte[] SilentWav()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray());
        w.Write(36);
        w.Write("WAVEfmt "u8.ToArray());
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(22050);
        w.Write(22050 * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8.ToArray());
        w.Write(0);
        w.Flush();
        return ms.ToArray();
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
