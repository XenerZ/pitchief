namespace PitChief.Telemetry.Live;

/// <summary>A stored reference selection; <see cref="LapId"/> is set only for <see cref="ReferenceKind.Lap"/>.</summary>
public sealed record ReferenceChoice(ReferenceKind Kind, long? LapId);
