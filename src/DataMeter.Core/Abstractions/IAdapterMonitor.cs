using DataMeter.Core.Models;

namespace DataMeter.Core.Abstractions;

public interface IAdapterMonitor : IDisposable
{
    event Action<IReadOnlyList<AdapterInfo>>? AdaptersChanged;
    IReadOnlyList<AdapterInfo> CurrentAdapters { get; }
    IReadOnlyList<AdapterInfo> Refresh();
}
