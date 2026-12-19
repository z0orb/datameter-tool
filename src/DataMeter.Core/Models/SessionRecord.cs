namespace DataMeter.Core.Models;

public sealed record SessionRecord(
    long Id,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? EndedAtUtc,
    int ActiveSeconds,
    AdapterSelectionMode AdapterMode,
    string? AdapterId,
    string AdapterName,
    AdapterKind AdapterKind,
    bool WasMetered,
    long TotalRxBytes,
    long TotalTxBytes,
    SessionStatus Status,
    string Note,
    string? TopAppName = null)
{
    public long TotalBytes => TotalRxBytes + TotalTxBytes;
}
