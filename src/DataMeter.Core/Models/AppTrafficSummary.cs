namespace DataMeter.Core.Models;

public sealed record AppTrafficSummary(
    string AppKey,
    string DisplayName,
    string ExecutablePath,
    bool IsService,
    IReadOnlyList<string> ServiceNames,
    long RxBytes,
    long TxBytes,
    long RateRxBps,
    long RateTxBps,
    long PeakRxBps,
    long PeakTxBps,
    long TcpRxBytes,
    long TcpTxBytes,
    long UdpRxBytes,
    long UdpTxBytes,
    int FirstSeenSecond,
    int LastSeenSecond,
    bool AllProcessesExited,
    IReadOnlyList<ProcessTrafficSnapshot> Processes,
    long ForegroundBytes = 0,
    long BackgroundBytes = 0,
    IReadOnlyList<DomainTrafficSummary>? TopDomains = null)
{
    public long TotalBytes => RxBytes + TxBytes;
    public long RateTotalBps => RateRxBps + RateTxBps;
    public IReadOnlyList<DomainTrafficSummary> Domains => TopDomains ?? [];
}
