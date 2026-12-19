namespace DataMeter.Core.Models;

public sealed record AppSecondSample(
    int SecondOffset,
    string AppKey,
    string DisplayName,
    bool IsService,
    long TcpRxBytes,
    long TcpTxBytes,
    long UdpRxBytes,
    long UdpTxBytes,
    bool IsForeground,
    string? ForegroundWindowTitle,
    IReadOnlyList<DomainTrafficSummary> Domains)
{
    public long RxBytes => TcpRxBytes + UdpRxBytes;
    public long TxBytes => TcpTxBytes + UdpTxBytes;
    public long TotalBytes => RxBytes + TxBytes;
}
