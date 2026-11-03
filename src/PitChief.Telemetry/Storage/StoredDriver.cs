namespace PitChief.Telemetry.Storage;

/// <summary>A rival in one stored session; <see cref="Key"/> is the snapshot's driver key.</summary>
public sealed record StoredDriver(long Id, long SessionId, string Key, string Name, string? Number, string? Car, string? CarClass);
