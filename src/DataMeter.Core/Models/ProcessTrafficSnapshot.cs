namespace DataMeter.Core.Models;

public sealed record ProcessTrafficSnapshot(
    int ProcessId,
    long StartTimeTicks,
    long RxBytes,
    long TxBytes,
    long RateRxBps,
    long RateTxBps,
    bool Exited);
