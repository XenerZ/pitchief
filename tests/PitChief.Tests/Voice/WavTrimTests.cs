using PitChief.Voice;

namespace PitChief.Tests.Voice;

/// <summary>Piper leaves up to half a second of silence around a phrase: the spotter's "lewa" must start at once.</summary>
public sealed class WavTrimTests
{
    private const int Rate = 22050;

    /// <summary>A 16-bit mono WAV: <paramref name="lead"/> s silence, <paramref name="sound"/> s of a tone, <paramref name="tail"/> s silence.</summary>
    private static byte[] Wav(double lead, double sound, double tail, short noise = 0)
    {
        var samples = new List<short>();
        for (var i = 0; i < (int)(lead * Rate); i++) samples.Add(noise);
        for (var i = 0; i < (int)(sound * Rate); i++) samples.Add((short)(8000 * Math.Sin(i * 0.1)));
        for (var i = 0; i < (int)(tail * Rate); i++) samples.Add(noise);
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

    [Fact]
    public void Silence_around_a_phrase_is_cut_to_a_short_margin()
    {
        var trimmed = WavTrim.Trim(Wav(0.5, 0.6, 0.4));

        Assert.Equal(0.6 + WavTrim.LeadSeconds + WavTrim.TailSeconds, Seconds(trimmed), 0.01);
        Assert.Equal(trimmed.Length - 8, BitConverter.ToInt32(trimmed, 4));
        Assert.Equal(trimmed.Length - 44, BitConverter.ToInt32(trimmed, 40));
    }

    [Fact]
    public void Quiet_noise_counts_as_silence()
    {
        Assert.Equal(0.6 + WavTrim.LeadSeconds + WavTrim.TailSeconds, Seconds(WavTrim.Trim(Wav(0.3, 0.6, 0.3, noise: 120))), 0.01);
    }

    [Fact]
    public void A_clip_without_silence_or_without_sound_is_left_as_it_is()
    {
        var tight = Wav(0, 0.5, 0);
        var silent = Wav(0.5, 0, 0);

        Assert.Equal(tight, WavTrim.Trim(tight));
        Assert.Equal(silent, WavTrim.Trim(silent));
    }
}
