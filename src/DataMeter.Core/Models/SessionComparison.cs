namespace DataMeter.Core.Models;

public sealed record SessionComparisonSummary(
    SessionRecord SessionA,
    SessionRecord SessionB,
    long SessionATotalBytes,
    long SessionBTotalBytes,
    long DeltaTotalBytes,
    double? DeltaTotalPercent,
    long SessionARxBytes,
    long SessionBRxBytes,
    long DeltaRxBytes,
    long SessionATxBytes,
    long SessionBTxBytes,
    long DeltaTxBytes,
    double SessionABytesPerHour,
    double SessionBBytesPerHour,
    double DeltaBytesPerHour,
    double? DeltaBytesPerHourPercent);

public sealed record CategoryComparisonRow(
    ActionCategory Category,
    long SessionABytes,
    long SessionBBytes,
    long DeltaBytes,
    double SessionABytesPerHour,
    double SessionBBytesPerHour,
    double DeltaBytesPerHour);

public sealed record AppComparisonRow(
    string AppKey,
    string DisplayName,
    bool IsService,
    long SessionABytes,
    long SessionBBytes,
    long DeltaBytes,
    double SessionABytesPerHour,
    double SessionBBytesPerHour,
    double DeltaBytesPerHour,
    long SessionARxBytes,
    long SessionATxBytes,
    long SessionBRxBytes,
    long SessionBTxBytes);

public sealed record SessionComparisonReport(
    SessionComparisonSummary Summary,
    IReadOnlyList<CategoryComparisonRow> Categories,
    IReadOnlyList<AppComparisonRow> Apps);
