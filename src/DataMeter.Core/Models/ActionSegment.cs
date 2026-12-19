namespace DataMeter.Core.Models;

public sealed record ActionSegment(
    string AppKey,
    string DisplayName,
    ActionCategory Category,
    string SummaryLabel,
    string? WindowContext,
    IReadOnlyList<DomainTrafficSummary> TopDomains,
    int StartSecond,
    int EndSecond,
    long RxBytes,
    long TxBytes,
    long AvgBps,
    long PeakBps,
    double UdpRatio,
    double ForegroundRatio,
    AttributionConfidence Confidence)
{
    public long TotalBytes => RxBytes + TxBytes;
    public int DurationSeconds => Math.Max(1, EndSecond - StartSecond + 1);
}
