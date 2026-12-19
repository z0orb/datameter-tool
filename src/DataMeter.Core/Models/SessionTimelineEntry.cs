namespace DataMeter.Core.Models;

public sealed record SessionTimelineEntry(
    int SecondOffset,
    long RxBytes,
    long TxBytes,
    string? TopAppKey,
    string? ForegroundAppKey,
    string? ForegroundTitle)
{
    public long TotalBytes => RxBytes + TxBytes;
}
