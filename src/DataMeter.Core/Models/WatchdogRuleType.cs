namespace DataMeter.Core.Models;

public enum WatchdogRuleType
{
    BackgroundAppSpike,
    SessionBudgetWarning,
    SessionBudgetExceeded,
    BackgroundUploadPingKiller,
}
