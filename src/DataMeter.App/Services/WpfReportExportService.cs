using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace DataMeter.App.Services;

public sealed class WpfReportExportService : IReportExportService
{
    public void CopyTextToClipboard(string text)
    {
        Clipboard.SetText(text);
    }

    public string? PromptSaveFile(string defaultFileName, string filter)
    {
        var dialog = new SaveFileDialog
        {
            FileName = defaultFileName,
            Filter = filter,
            OverwritePrompt = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public void WriteAllText(string path, string content)
    {
        File.WriteAllText(path, content);
    }
}
