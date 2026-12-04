using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>Chatterbox adds sounds after short phrases: keep the first utterance only (spike S4a2).</summary>
public sealed class SpeechTrimTests
{
    private const int Rate = 24000;

    /// <summary>A 16-bit mono WAV from pieces: (seconds, amplitude 0 = silence).</summary>
    private static byte[] Wav(params (double Seconds, double Amplitude)[] pieces)
    {
        var samples = new List<short>();
        foreach (var (seconds, amplitude) in pieces)
        {
            for (var i = 0; i < (int)(seconds * Rate); i++)
                samples.Add((short)(amplitude * 32767 * Math.Sin(i * 0.05)));
        }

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

    private static double Seconds(byte[] wav) => (wav.Length - 44) / 2.0 / Rate;

    private const double Margins = SpeechTrim.LeadSeconds + SpeechTrim.TailSeconds;

    [Fact]
    public void Silence_around_a_word_is_cut_to_the_margins()
    {
        var trimmed = SpeechTrim.KeepFirstUtterance(Wav((0.5, 0), (0.5, 0.3), (0.5, 0)));

        Assert.Equal(0.5 + Margins, Seconds(trimmed), 0.02);
        Assert.Equal(trimmed.Length - 8, BitConverter.ToInt32(trimmed, 4));
        Assert.Equal(trimmed.Length - 44, BitConverter.ToInt32(trimmed, 40));
    }

    [Fact]
    public void A_longer_pause_is_kept_when_the_caller_allows_it()
    {
        // An own phrase of several words: "Fiu fiu fiu, jazda" said with feeling pauses longer than 0.35 s.
        var wav = Wav((0.4, 0.3), (0.5, 0), (0.4, 0.3), (0.3, 0));

        Assert.Equal(1.3 + SpeechTrim.TailSeconds, Seconds(SpeechTrim.KeepFirstUtterance(wav, SpeechTrim.PhrasePauseSeconds)), 0.02);
    }

    [Fact]
    public void Sounds_after_a_pause_are_dropped()
    {
        // The tone starts at the first sample: no lead margin is available, only the tail.
        Assert.Equal(0.4 + SpeechTrim.TailSeconds, Seconds(SpeechTrim.KeepFirstUtterance(Wav((0.4, 0.3), (0.4, 0), (0.3, 0.3)))), 0.02);
    }

    [Fact]
    public void A_short_comma_pause_is_kept()
    {
        // Speech fills the whole clip, so it all stays.
        Assert.Equal(1.0, Seconds(SpeechTrim.KeepFirstUtterance(Wav((0.4, 0.3), (0.2, 0), (0.4, 0.3)))), 0.02);
    }

    [Fact]
    public void A_clip_without_speech_or_not_16_bit_is_returned_as_it_is()
    {
        var silent = Wav((1.0, 0));
        var notWav = new byte[] { 1, 2, 3 };

        Assert.Same(silent, SpeechTrim.KeepFirstUtterance(silent));
        Assert.Same(notWav, SpeechTrim.KeepFirstUtterance(notWav));
    }
}
