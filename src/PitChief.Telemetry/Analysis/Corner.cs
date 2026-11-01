namespace PitChief.Telemetry.Analysis;

/// <summary>A corner on the 500-point lap map; indices are cyclic (mod 500) and may cross the start/finish line.</summary>
public sealed record Corner(int Number, int ApexIndex, int EntryIndex, int ExitIndex);
