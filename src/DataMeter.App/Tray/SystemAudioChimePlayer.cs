using System.Media;

namespace DataMeter.App.Tray;

public sealed class SystemAudioChimePlayer : IAudioChimePlayer
{
    public void PlayAlertChime()
    {
        try
        {
            SystemSounds.Exclamation.Play();
        }
        catch
        {
            // Ignore audio playback errors on systems without an active sound device.
        }
    }
}
