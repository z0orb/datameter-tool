using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface IProcessMetadataResolver
{
    ProcessMetadata Resolve(int processId, long startTimeTicks, string? fallbackImageName = null);
    void Evict(int processId);
}
