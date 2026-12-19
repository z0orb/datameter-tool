namespace DataMeter.Core.Models;

public sealed record SessionAppSampleRecord(
    int SecondOffset,
    string AppKey,
    long RxBytes,
    long TxBytes,
    long UdpBytes,
    long TcpBytes)
{
    public long TotalBytes => RxBytes + TxBytes;
}
