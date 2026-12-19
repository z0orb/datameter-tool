namespace DataMeter.Core.Models;

public sealed record DomainTrafficSummary(
    string Domain,
    string DisplayLabel,
    long RxBytes,
    long TxBytes,
    int HitCount)
{
    public long TotalBytes => RxBytes + TxBytes;
}
