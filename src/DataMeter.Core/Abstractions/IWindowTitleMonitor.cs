using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface IWindowTitleMonitor
{
    WindowTitlePrivacyMode PrivacyMode { get; set; }
    WindowSample? GetForegroundWindow();
}
