using System.Diagnostics;

namespace DataMeter.App.Services;

public sealed class WindowsSystemSettingsLauncher : ISystemSettingsLauncher
{
    public void OpenUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch failures when settings URIs are unavailable.
        }
    }
}
