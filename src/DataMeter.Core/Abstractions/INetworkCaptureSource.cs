using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface INetworkCaptureSource : IDisposable
{
    event Action<TrafficEvent>? TrafficReceived;
    long DroppedEventCount { get; }
    bool IsRunning { get; }
    void Start();
    void Stop();
}
