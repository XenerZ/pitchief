namespace PitChief.UI;

/// <summary>Native "open file" dialog, provided by the host.</summary>
public interface IFilePicker
{
    /// <summary>
    /// Shows the dialog for files with <paramref name="extension"/> (e.g. ".pcrec"), described as
    /// <paramref name="description"/>; returns the chosen file, or null when the user cancelled.
    /// </summary>
    string? PickFile(string? initialFolder, string description, string extension);
}
