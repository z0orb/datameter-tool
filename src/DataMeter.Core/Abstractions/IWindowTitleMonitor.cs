using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface IWindowTitleMonitor
{
    WindowSample? GetForegroundWindow();
}
