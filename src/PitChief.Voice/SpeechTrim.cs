namespace PitChief.Voice;

/// <summary>
/// Keeps the first utterance of a generated phrase: Chatterbox adds sounds after short texts (spike S4a2). Speech =
/// a <see cref="FrameSeconds"/> frame with RMS above <see cref="SpeechRms"/> (−1..1); the clip runs from
/// <see cref="LeadSeconds"/> before the first speech frame to the first pause of <c>pauseSeconds</c> (<see cref="PauseSeconds"/>;
/// <see cref="PhrasePauseSeconds"/> for an own phrase of several words, whose pauses with feeling run longer), plus
/// <see cref="TailSeconds"/>. Works on 16-bit mono PCM WAV with a 44-byte header (what voicegen.py writes).
/// </summary>
public static class SpeechTrim
{
    public const double FrameSeconds = 0.02;
    public const double SpeechRms = 0.02;
    public const double PauseSeconds = 0.35;
    public const double LeadSeconds = 0.02;
    public const double TailSeconds = 0.06;
    public const double PhrasePauseSeconds = 0.8;

    public static byte[] KeepFirstUtterance(byte[] wav16, double pauseSeconds = PauseSeconds)
    {
        ArgumentNullException.ThrowIfNull(wav16);
        if (wav16.Length <= 44 || BitConverter.ToInt16(wav16, 22) != 1 || BitConverter.ToInt16(wav16, 34) != 16) return wav16;

        var rate = BitConverter.ToInt32(wav16, 24);
        var count = (wav16.Length - 44) / 2;
        var frame = Math.Max(1, (int)(rate * FrameSeconds));
        var frames = count / frame;
        int first = -1, end = -1, quiet = 0;
        var pauseFrames = (int)Math.Round(pauseSeconds / FrameSeconds);
        for (var f = 0; f < frames; f++)
        {
            double energy = 0;
            for (var i = f * frame; i < (f + 1) * frame; i++)
            {
                var v = BitConverter.ToInt16(wav16, 44 + 2 * i) / 32768.0;
                energy += v * v;
            }

            var speech = Math.Sqrt(energy / frame) > SpeechRms;
            if (first < 0)
            {
                if (!speech) continue;
                first = end = f;
                continue;
            }

            if (speech)
            {
                end = f;
                quiet = 0;
            }
            else if (++quiet >= pauseFrames)
            {
                break;
            }
        }

        if (first < 0) return wav16;
        var from = Math.Max(0, first * frame - (int)(rate * LeadSeconds));
        var to = Math.Min(count, (end + 1) * frame + (int)(rate * TailSeconds));
        var dataBytes = (to - from) * 2;
        var result = new byte[44 + dataBytes];
        Array.Copy(wav16, result, 44);
        Array.Copy(wav16, 44 + from * 2, result, 44, dataBytes);
        BitConverter.GetBytes(36 + dataBytes).CopyTo(result, 4);
        BitConverter.GetBytes(dataBytes).CopyTo(result, 40);
        return result;
    }
}
