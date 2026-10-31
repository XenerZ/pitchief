using PitChief.Supervisor;
using PitChief.Supervisor.Updates;

namespace PitChief.UI;

/// <summary>The objects that exist only once a CrewChief install is known: the supervisor and the updater bound to it.</summary>
public sealed record CrewChiefSession(ICrewChiefSupervisor Supervisor, UpdateInstaller Updater);
