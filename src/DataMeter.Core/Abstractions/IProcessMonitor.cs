using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface IProcessMonitor : IDisposable
{
    event Action<ProcessLifecycleEvent>? ProcessEventReceived;
    void Start();
    void Stop();
}
