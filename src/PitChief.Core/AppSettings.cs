namespace PitChief.Core;

public sealed record AppSettings
{
    public string? CrewChiefFolder { get; init; }
    public string? LastGameId { get; init; }
    public string? LastProfile { get; init; }
    public string Language { get; init; } = "pl";
    public bool ReplaceShortcuts { get; init; }
    public int BrokerPort { get; init; } = 1883;
    public string DriverTopicName { get; init; } = "pitchief";
    public int? LastLaunchedPid { get; init; }
    public DateTimeOffset? LastLaunchedAt { get; init; }
}
