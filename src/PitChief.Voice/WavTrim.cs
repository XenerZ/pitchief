namespace PitChief.Voice;

/// <summary>
/// Cuts the silence Piper leaves around a phrase (up to half a second) down to a short margin, so a spotter call starts
/// at once and pieces of a call follow each other without gaps. Works on 16-bit mono PCM WAV with a 44-byte header.
/// </summary>
public static class WavTrim
{
    public const double LeadSeconds = 0.02;
    public const double TailSeconds = 0.06;

    /// <summary>Samples quieter than this (of 32767) are silence: Piper's noise floor stays far below it.</summary>
    public const int Threshold = 500;

    public static byte[] Trim(byte[] wav)
    {
        ArgumentNullException.ThrowIfNull(wav);
        if (wav.Length <= 44 || BitConverter.ToInt16(wav, 22) != 1 || BitConverter.ToInt16(wav, 34) != 16) return wav;

        var rate = BitConverter.ToInt32(wav, 24);
        var count = (wav.Length - 44) / 2;
        int first = -1, last = -1;
        for (var i = 0; i < count; i++)
        {
            if (Math.Abs((int)BitConverter.ToInt16(wav, 44 + 2 * i)) <= Threshold) continue;
            if (first < 0) first = i;
            last = i;
        }

        if (first < 0) return wav;
        var from = Math.Max(0, first - (int)(LeadSeconds * rate));
        var to = Math.Min(count, last + 1 + (int)(TailSeconds * rate));
        if (from == 0 && to == count) return wav;

        var dataBytes = (to - from) * 2;
        var result = new byte[44 + dataBytes];
        Array.Copy(wav, result, 44);
        Array.Copy(wav, 44 + from * 2, result, 44, dataBytes);
        BitConverter.GetBytes(36 + dataBytes).CopyTo(result, 4);
        BitConverter.GetBytes(dataBytes).CopyTo(result, 40);
        return result;
    }
}
