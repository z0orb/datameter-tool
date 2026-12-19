using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface IDnsMonitor : IDisposable
{
    event Action<DnsRecord>? DnsRecordReceived;

    void Start();

    void Stop();
}
