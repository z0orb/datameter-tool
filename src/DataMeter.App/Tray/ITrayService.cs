using DataMeter.Core.Models;

namespace DataMeter.App.Tray;

public interface ITrayService : IToastNotifier, IDisposable
{
    bool MinimizeToTray { get; set; }
    bool CloseToTray { get; set; }

    void Initialize(Action openWindow, Action exitApplication);
    void UpdateState(SessionState sessionState, bool hasUnreadAlert, long tickRxBytes, long tickTxBytes, long totalBytes);
    void ClearAlertIndicator();
}
