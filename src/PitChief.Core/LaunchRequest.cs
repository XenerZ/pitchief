namespace PitChief.Core;

/// <summary>What to start CrewChief with: a game id (as in <c>-game</c>) and a profile name without <c>.json</c>.</summary>
public sealed record LaunchRequest(string GameId, string ProfileName);
