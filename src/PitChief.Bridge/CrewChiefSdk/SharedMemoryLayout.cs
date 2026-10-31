namespace PitChief.Bridge.CrewChiefSdk;

// Layout of the CrewChief V4 shared-memory region, ported from CrewChiefV4SDK / CrewChiefV4 SharedMemory.cs
// (MIT, Britton IT Ltd; see LICENSE-CrewChief.txt). Verified against a live CrewChief in the M0 spike:
//   header (16 B): ver, numVars, varHeaderOffset, bufOffset            (4 x Int32)
//   var header (400 B) at varHeaderOffset + 400 * i:
//       type@0, typeSize@4, offset@8 (relative to bufOffset), count@12, name@16 (UTF-16, 64 B)
//   value of a variable i lives at bufOffset + offset

/// <summary>CrewChief's <c>VarType</c> enum (numeric values are part of the wire format).</summary>
internal enum VarType
{
    Char = 0,
    Bool = 1,
    WChar = 2,
    Int = 3,
    Float = 4,
    Double = 5,
    Int64 = 6,
    StringArray = 7,
    WStringArray = 8,
}

/// <summary>Port of <c>CrewChiefSharedHeader</c>.</summary>
internal readonly record struct SharedHeader(int Version, int NumVars, int VarHeaderOffset, int BufOffset)
{
    public const int Size = 16;
}

/// <summary>
/// Port of <c>VarHeader</c> (description and unit are not read). <see cref="TypeSize"/> is the size of one element in
/// bytes; for <see cref="VarType.WStringArray"/> it is the byte size of one string slot (512 / 8192 in practice).
/// </summary>
internal readonly record struct VarHeader(VarType Type, int TypeSize, int Offset, int Count, string Name)
{
    public const int Size = 400;
    public const int NameOffset = 16;
    public const int NameBytes = 64;
}
