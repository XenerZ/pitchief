using PitChief.Core;

namespace PitChief.Supervisor.Installation;

/// <summary>A located CrewChief installation: its folder, exe version and resolved paths.</summary>
public sealed record CrewChiefInstall(string Folder, Version Version, CrewChiefPaths Paths);
