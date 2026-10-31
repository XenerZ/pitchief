using System.IO.MemoryMappedFiles;
using System.Text;
using PitChief.Bridge.CrewChiefSdk;

namespace PitChief.Bridge.SharedMemory;

/// <summary>
/// Reads CrewChief's shared-memory region read-only. The region is opened afresh on every <see cref="TryRead"/> (and
/// closed again before returning), so the reader never pins an old mapping: when CrewChief exits the region vanishes
/// and the next call returns <see langword="null"/>; when CrewChief restarts, the next call sees the new region and
/// its header and variable table are re-read. <see cref="TryRead"/> never throws.
/// </summary>
public sealed class SharedMemoryReader(string regionName = @"Local\CrewChiefV4") : ISharedMemorySource, IDisposable
{
    private const int MaxVariables = 1000;
    private const int MaxSlots = 64;
    private const int MaxStringSlotBytes = 1 << 16;

    private volatile bool _disposed;

    public CrewChiefSharedSnapshot? TryRead()
    {
        if (_disposed) return null;

        MemoryMappedFile file;
        try
        {
            file = MemoryMappedFile.OpenExisting(regionName, MemoryMappedFileRights.Read);
        }
        catch (Exception)
        {
            // Region missing (CrewChief not running / shared memory disabled) or not accessible.
            return null;
        }

        try
        {
            using (file)
            using (var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                return ReadSnapshot(view);
        }
        catch (Exception)
        {
            // Region closed or torn down mid-read, or the header/variable table is garbage: report "no data".
            return null;
        }
    }

    public void Dispose() => _disposed = true;

    private static CrewChiefSharedSnapshot? ReadSnapshot(MemoryMappedViewAccessor view)
    {
        var header = new SharedHeader(view.ReadInt32(0), view.ReadInt32(4), view.ReadInt32(8), view.ReadInt32(12));
        if (header.NumVars <= 0 || header.NumVars > MaxVariables) return null; // not (yet) initialised, or garbage
        if (header.VarHeaderOffset < 0 || header.BufOffset < 0) return null;

        var vars = new Dictionary<string, VarHeader>(header.NumVars, StringComparer.Ordinal);
        for (var i = 0; i < header.NumVars; i++)
        {
            var position = header.VarHeaderOffset + VarHeader.Size * i;
            var name = ReadWString(view, position + VarHeader.NameOffset, VarHeader.NameBytes);
            vars[name] = new VarHeader(
                (VarType)view.ReadInt32(position + 0),
                view.ReadInt32(position + 4),
                view.ReadInt32(position + 8),
                view.ReadInt32(position + 12),
                name);
        }

        int ReadInt(string name) =>
            vars.TryGetValue(name, out var h) && h.Count >= 1 ? view.ReadInt32(header.BufOffset + h.Offset) : 0;

        var isPlaying = vars.TryGetValue("phraseIsPlaying", out var playing) &&
                        view.ReadBoolean(header.BufOffset + playing.Offset);

        return new CrewChiefSharedSnapshot(
            UpdateStatus: ReadInt("updateStatus"),
            TickRate: ReadInt("tickRate"),
            TickCount: ReadInt("tickCount"),
            LastPhraseIndex: ReadInt("lastPhraseIndex"),
            Phrases: ReadPhrases(view, header, vars),
            IsPlaying: isPlaying);
    }

    private static IReadOnlyList<SharedPhrase> ReadPhrases(
        MemoryMappedViewAccessor view, SharedHeader header, Dictionary<string, VarHeader> vars)
    {
        if (!vars.TryGetValue("phraseSequenceIds", out var sequenceIds) ||
            !vars.TryGetValue("phraseFileTimes", out var fileTimes) ||
            !vars.TryGetValue("phraseVoiceNames", out var voiceNames) ||
            !vars.TryGetValue("phrasePhrases", out var texts) ||
            !vars.TryGetValue("phrasesVoiceType", out var voiceTypes))
            return [];

        var slots = Math.Min(MaxSlots, Math.Min(
            Math.Min(sequenceIds.Count, fileTimes.Count),
            Math.Min(Math.Min(voiceNames.Count, texts.Count), voiceTypes.Count)));
        if (voiceNames.TypeSize is <= 0 or > MaxStringSlotBytes || texts.TypeSize is <= 0 or > MaxStringSlotBytes)
            return [];

        var phrases = new List<SharedPhrase>(Math.Max(slots, 0));
        for (var i = 0; i < slots; i++)
        {
            var fileTime = view.ReadInt64(header.BufOffset + fileTimes.Offset + fileTimes.TypeSize * i);
            var voiceName = ReadWString(view, header.BufOffset + voiceNames.Offset + voiceNames.TypeSize * i, voiceNames.TypeSize);
            var text = ReadWString(view, header.BufOffset + texts.Offset + texts.TypeSize * i, texts.TypeSize);
            if (fileTime == 0 && text.Length == 0 && voiceName.Length == 0) continue; // never-written slot

            phrases.Add(new SharedPhrase(
                view.ReadInt32(header.BufOffset + sequenceIds.Offset + sequenceIds.TypeSize * i),
                ToTime(fileTime),
                voiceName,
                text,
                ToVoice(view.ReadInt32(header.BufOffset + voiceTypes.Offset + voiceTypes.TypeSize * i))));
        }
        return phrases;
    }

    // phraseFileTimes are Windows FILETIME values (UTC). 0 or out-of-range values map to default (no time).
    private static DateTimeOffset ToTime(long fileTime)
    {
        if (fileTime <= 0) return default;
        try
        {
            return new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime), TimeSpan.Zero);
        }
        catch (ArgumentOutOfRangeException)
        {
            return default;
        }
    }

    // 0 chief, 1 spotter, 2 you; anything else is treated as the chief.
    private static PhraseVoice ToVoice(int voiceType) => voiceType switch
    {
        1 => PhraseVoice.Spotter,
        2 => PhraseVoice.You,
        _ => PhraseVoice.Chief,
    };

    // UTF-16 string stored in a fixed-size slot, NUL-terminated (bytes after the terminator are stale leftovers).
    private static string ReadWString(MemoryMappedViewAccessor view, int position, int byteLength)
    {
        var data = new byte[byteLength & ~1];
        view.ReadArray(position, data, 0, data.Length);
        var text = Encoding.Unicode.GetString(data);
        var end = text.IndexOf('\0');
        return end < 0 ? text : text[..end];
    }
}
