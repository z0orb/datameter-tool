namespace DataMeter.Core.Models;

public sealed record SpikeEvent(
    int StartSecond,
    int EndSecond,
    long TotalBytes,
    long RxBytes,
    long TxBytes,
    long PeakBps,
    string PrimaryAppKey,
    string PrimaryAppName,
    ActionCategory Category,
    string SummaryLabel,
    string? WindowContext,
    IReadOnlyList<DomainTrafficSummary> TopDomains);
