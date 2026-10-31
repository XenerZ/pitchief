using PitChief.Supervisor.Updates;

namespace PitChief.UI;

/// <summary>Outcome of <see cref="AppController.InstallUpdateAsync"/>.</summary>
/// <param name="Update">What the MSI install did.</param>
/// <param name="ShortcutsReplaced">
/// False when <c>ReplaceShortcuts</c> is on and removing the CrewChief shortcut the MSI re-created failed (UAC declined,
/// delete failed or threw); true otherwise, including when nothing had to be removed.
/// </param>
public sealed record UpdateInstallResult(UpdateResult Update, bool ShortcutsReplaced);
