namespace DataMeter.App.Services;

public interface IReportExportService
{
    void CopyTextToClipboard(string text);
    string? PromptSaveFile(string defaultFileName, string filter);
    void WriteAllText(string path, string content);
}
