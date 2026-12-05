using PitChief.Voice;

namespace PitChief.Tests.Fakes;

/// <summary>
/// A voice engine that writes a 16-bit 24 kHz WAV per phrase: 0.2 s silence, a tone of 0.05 s per character, 0.5 s
/// silence, then 0.3 s of "made-up" sound (what SpeechTrim must cut). Texts in <see cref="Refuse"/> fail.
/// </summary>
public sealed class FakeVoiceEngine : IVoiceEngine
{
    public const int Rate = 24000;

    public List<string> Said { get; } = [];

    public List<string> Samples { get; } = [];

    /// <summary>Every phrase with the speed and expression it was asked for.</summary>
    public List<(string Text, double Speed, double Expression)> Deliveries { get; } = [];

    public HashSet<string> Refuse { get; } = [];

    /// <summary>Texts answered "ok" without a file written (seen when answers went to the wrong commands).</summary>
    public HashSet<string> NoFile { get; } = [];

    /// <summary>Thrown by LoadVoiceAsync (a refused sample).</summary>
    public string? SampleError { get; set; }

    /// <summary>Runs before each phrase (e.g. to cancel the job mid-way).</summary>
    public Action<int>? BeforeSay { get; set; }

    /// <summary>Runs after a phrase's file is written, before the answer (e.g. a pause that comes too late to stop it).</summary>
    public Action<int>? AfterSay { get; set; }

    public bool Disposed { get; private set; }

    /// <summary>How often the engine was started (once per process the service made).</summary>
    public int Starts { get; private set; }

    /// <summary>An error answer for the phrase with this index (null: say it).</summary>
    public Func<int, string?>? ErrorAt { get; set; }

    public Task<EngineHello> StartAsync(CancellationToken ct)
    {
        Starts++;
        return Task.FromResult(new EngineHello("cuda", 10));
    }

    /// <summary>Awaited before a voice loads (to hold an add in its sample check).</summary>
    public Func<Task>? BeforeLoad { get; set; }

    public async Task<double> LoadVoiceAsync(string sampleFile, CancellationToken ct)
    {
        if (BeforeLoad is { } wait) await wait();
        if (SampleError is { } error) throw new VoiceSampleException(error);
        Samples.Add(sampleFile);
        return 20.0;
    }

    public Task<SayResult> SayAsync(string text, string language, string outFile, double speed, double expression, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        BeforeSay?.Invoke(Said.Count);
        ct.ThrowIfCancellationRequested();
        Said.Add(text);
        Deliveries.Add((text, speed, expression));
        if (ErrorAt?.Invoke(Said.Count - 1) is { } error) return Task.FromResult(new SayResult(false, 0, error));
        if (Refuse.Contains(text)) return Task.FromResult(new SayResult(false, 0, "refused"));
        if (NoFile.Contains(text)) return Task.FromResult(new SayResult(true, 1.0, null));
        var wav = Wav(0.2, 0.05 * text.Length, 0.5, 0.3);
        File.WriteAllBytes(outFile, wav);
        AfterSay?.Invoke(Said.Count);
        return Task.FromResult(new SayResult(true, (wav.Length - 44) / 2.0 / Rate, null));
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    public static byte[] Wav(double lead, double speech, double pause, double junk)
    {
        var samples = new List<short>();
        void Piece(double seconds, double amplitude)
        {
            for (var i = 0; i < (int)(seconds * Rate); i++) samples.Add((short)(amplitude * 32767 * Math.Sin(i * 0.05)));
        }

        Piece(lead, 0);
        Piece(speech, 0.3);
        Piece(pause, 0);
        Piece(junk, 0.3);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray());
        w.Write(36 + samples.Count * 2);
        w.Write("WAVEfmt "u8.ToArray());
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8.ToArray());
        w.Write(samples.Count * 2);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}
