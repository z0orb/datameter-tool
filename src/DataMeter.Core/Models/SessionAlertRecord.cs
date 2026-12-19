namespace DataMeter.Core.Models;

public sealed record SessionAlertRecord(
    long Id,
    int SecondOffset,
    string RuleType,
    string? AppKey,
    string Message,
    long TriggerBytes,
    DateTimeOffset CreatedAtUtc);
