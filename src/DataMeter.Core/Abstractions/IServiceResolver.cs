namespace DataMeter.Core.Abstractions;

public interface IServiceResolver
{
    IReadOnlyList<string> GetServiceNames(int processId);
    void Refresh();
}
