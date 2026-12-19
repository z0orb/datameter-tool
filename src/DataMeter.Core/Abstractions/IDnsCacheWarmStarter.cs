using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface IDnsCacheWarmStarter
{
    IReadOnlyList<DnsRecord> ReadLocalCache();
}
