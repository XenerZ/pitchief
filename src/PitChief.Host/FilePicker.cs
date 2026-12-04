using Microsoft.Win32;
using PitChief.UI;

namespace PitChief.Host;

/// <summary>WPF's native "open file" dialog.</summary>
public sealed class FilePicker : IFilePicker
{
    public string? PickFile(string? initialFolder, string description, string extension)
    {
        var pattern = "*" + extension;
        var dialog = new OpenFileDialog
        {
            Multiselect = false,
            CheckFileExists = true,
            Filter = $"{description} ({pattern})|{pattern}",
            DefaultExt = extension,
        };
        if (!string.IsNullOrWhiteSpace(initialFolder) && Directory.Exists(initialFolder))
            dialog.InitialDirectory = initialFolder;

        var owner = System.Windows.Application.Current?.MainWindow;
        var accepted = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return accepted == true ? dialog.FileName : null;
    }

    public string? SaveFile(string description, string extension, string fileName)
    {
        var pattern = "*" + extension;
        var dialog = new SaveFileDialog
        {
            Filter = $"{description} ({pattern})|{pattern}",
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = fileName,
        };
        var owner = System.Windows.Application.Current?.MainWindow;
        var accepted = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return accepted == true ? dialog.FileName : null;
    }
}
