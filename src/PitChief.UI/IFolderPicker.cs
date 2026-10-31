namespace PitChief.UI;

/// <summary>Native "choose folder" dialog, provided by the host.</summary>
public interface IFolderPicker
{
    /// <summary>Shows the dialog; returns the chosen folder, or null when the user cancelled.</summary>
    string? PickFolder(string? initialFolder);
}
