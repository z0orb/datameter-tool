namespace DataMeter.Core.Models;

public sealed record AlertEvent(
    int SecondOffset,
    WatchdogRuleType RuleType,
    string? AppKey,
    string? DisplayName,
    string Title,
    string Message,
    long TriggerBytes,
    DateTimeOffset TimestampUtc)
{
    public SessionAlertRecord ToSessionAlertRecord(long id = 0) => new(
        id,
        SecondOffset,
        FormatRuleType(RuleType),
        AppKey,
        Message,
        TriggerBytes,
        TimestampUtc);

    public static string FormatRuleType(WatchdogRuleType ruleType) => ruleType switch
    {
        WatchdogRuleType.BackgroundAppSpike => "background_spike",
        WatchdogRuleType.SessionBudgetWarning => "budget_warning",
        WatchdogRuleType.SessionBudgetExceeded => "budget_exceeded",
        WatchdogRuleType.BackgroundUploadPingKiller => "background_upload",
        _ => ruleType.ToString(),
    };
}
