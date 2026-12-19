namespace DataMeter.Core.Models;

public sealed record SecondTickSnapshot(
    int SecondOffset,
    DateTimeOffset TimestampUtc,
    SessionState State,
    long TickRxBytes,
    long TickTxBytes,
    long CumulativeRxBytes,
    long CumulativeTxBytes,
    long DroppedEventCount,
    IReadOnlyList<AppTrafficSummary> Apps);
