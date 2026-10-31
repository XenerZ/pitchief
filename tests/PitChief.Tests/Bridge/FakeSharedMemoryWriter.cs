using System.IO.MemoryMappedFiles;
using System.Text;

namespace PitChief.Tests.Bridge;

/// <summary>One phrase slot as CrewChief's <c>Phrase</c> struct would publish it.</summary>
public sealed record FakePhrase(int SequenceId, long FileTime, string VoiceName, string Text, int VoiceType);

/// <summary>
/// Test double for CrewChief's <c>SharedMemoryManager</c> (MIT, Britton IT Ltd): writes the same header, 400-byte
/// variable headers and value buffers into a named region. Region names are chosen per test, never
/// <c>Local\CrewChiefV4</c>.
/// </summary>
public sealed class FakeSharedMemoryWriter : IDisposable
{
    private const int RegionSize = 500000;
    private const int HeaderSize = 16;
    private const int VarHeaderSize = 400;

    // VarType values from CrewChief: ccBool = 1, ccInt = 3, ccInt64 = 6, wstringArray = 8.
    private const int CcBool = 1;
    private const int CcInt = 3;
    private const int CcInt64 = 6;
    private const int WStringArray = 8;

    private sealed record Var(int Type, int TypeSize, int Offset, int Count, string Name);

    private readonly MemoryMappedFile _file;
    private readonly MemoryMappedViewAccessor _view;
    private readonly Dictionary<string, Var> _vars = new();
    private readonly int _bufOffset;
    private int _tickCount;

    public static string UniqueRegionName() => @"Local\PitChiefTest_" + Guid.NewGuid().ToString("N");

    /// <param name="regionName">Named region to create (or open, as CrewChief does).</param>
    /// <param name="reverseVariableOrder">
    /// Publishes the variables in reverse order, so offsets differ from the real layout and only a by-name lookup works.
    /// </param>
    public FakeSharedMemoryWriter(string regionName, bool reverseVariableOrder = false)
    {
        _file = MemoryMappedFile.CreateOrOpen(regionName, RegionSize, MemoryMappedFileAccess.ReadWrite);
        _view = _file.CreateViewAccessor();

        // name, type, count, characters per element (wstringArray only)
        var layout = new List<(string Name, int Type, int Count, int Chars)>
        {
            ("updateStatus", CcInt, 1, 0),
            ("tickRate", CcInt, 1, 0),
            ("tickCount", CcInt, 1, 0),
            ("numTotalPhrases", CcInt, 1, 0),
            ("lastPhraseIndex", CcInt, 1, 0),
            ("phraseSequenceIds", CcInt, 10, 0),
            ("phraseFileTimes", CcInt64, 10, 0),
            ("phraseVoiceNames", WStringArray, 10, 256),
            ("phrasePhrases", WStringArray, 10, 4096),
            ("phrasesVoiceType", CcInt, 10, 0),
            ("phraseIsPlaying", CcBool, 1, 0),
        };
        if (reverseVariableOrder) layout.Reverse();

        var next = 0;
        foreach (var (name, type, count, chars) in layout)
        {
            var typeSize = TypeSize(type) * (type == WStringArray ? chars : 1);
            var v = new Var(type, typeSize, next, count, name);
            WriteVarHeader(HeaderSize + _vars.Count * VarHeaderSize, v);
            _vars[name] = v;
            next += typeSize * count;
        }

        _bufOffset = HeaderSize + VarHeaderSize * _vars.Count;
        WriteInt("updateStatus", 1); // connected
        WriteInt("tickRate", 0);
        _view.Write(0, 1);                // ver
        _view.Write(4, _vars.Count);      // numVars
        _view.Write(8, HeaderSize);       // varHeaderOffset
        _view.Write(12, _bufOffset);      // bufOffset
    }

    public void Tick(int tickRate = 40)
    {
        _tickCount++;
        WriteInt("tickRate", tickRate);
        WriteInt("updateStatus", 2); // updating
        WriteInt("tickCount", _tickCount);
    }

    public void SetTickCount(int value)
    {
        _tickCount = value;
        WriteInt("tickCount", value);
    }

    public void SetPlaying(bool playing) => _view.Write(_bufOffset + _vars["phraseIsPlaying"].Offset, playing);

    /// <summary>Writes phrases into slots 0.. as CrewChief's <c>WritePhrases</c> does.</summary>
    public void WritePhrases(params FakePhrase[] phrases) => WritePhrasesAt(0, phrases);

    /// <summary>Writes phrases starting at <paramref name="firstSlot"/> (ring-buffer simulation).</summary>
    public void WritePhrasesAt(int firstSlot, params FakePhrase[] phrases)
    {
        for (var i = 0; i < phrases.Length; i++)
        {
            var slot = firstSlot + i;
            var p = phrases[i];
            _view.Write(_bufOffset + _vars["phraseSequenceIds"].Offset + 4 * slot, p.SequenceId);
            _view.Write(_bufOffset + _vars["phraseFileTimes"].Offset + 8 * slot, p.FileTime);
            WriteWString("phraseVoiceNames", slot, p.VoiceName);
            WriteWString("phrasePhrases", slot, p.Text);
            _view.Write(_bufOffset + _vars["phrasesVoiceType"].Offset + 4 * slot, p.VoiceType);
        }
    }

    public void SetLastPhraseIndex(int index, int total)
    {
        WriteInt("lastPhraseIndex", index);
        WriteInt("numTotalPhrases", total);
    }

    /// <summary>Writes raw UTF-16 bytes into a phrase text slot (for NUL-termination tests).</summary>
    public void WriteRawPhraseText(int slot, byte[] utf16Bytes)
    {
        var v = _vars["phrasePhrases"];
        var buffer = new byte[v.TypeSize];
        utf16Bytes.CopyTo(buffer, 0);
        _view.WriteArray(_bufOffset + v.Offset + v.TypeSize * slot, buffer, 0, buffer.Length);
    }

    public void Dispose()
    {
        _view.Dispose();
        _file.Dispose();
    }

    private void WriteInt(string name, int value) => _view.Write(_bufOffset + _vars[name].Offset, value);

    private void WriteWString(string name, int slot, string value)
    {
        var v = _vars[name];
        var buffer = new byte[v.TypeSize];
        Encoding.Unicode.GetBytes(value).CopyTo(buffer, 0);
        _view.WriteArray(_bufOffset + v.Offset + v.TypeSize * slot, buffer, 0, buffer.Length);
    }

    private void WriteVarHeader(int position, Var v)
    {
        _view.Write(position, v.Type);
        _view.Write(position + 4, v.TypeSize);
        _view.Write(position + 8, v.Offset);
        _view.Write(position + 12, v.Count);
        var name = new byte[64];
        Encoding.Unicode.GetBytes(v.Name).CopyTo(name, 0);
        _view.WriteArray(position + 16, name, 0, name.Length);
        // desc (@80, 256 B) and unit (@336, 64 B) stay zero: the reader does not use them.
    }

    private static int TypeSize(int type) => type switch
    {
        CcBool => 1,
        WStringArray => 2,
        CcInt64 => 8,
        _ => 4,
    };
}
