using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public sealed class AlertLogItemViewModel(AlertEvent alert)
{
    public AlertEvent Alert { get; } = alert;
    public int SecondOffset => Alert.SecondOffset;
    public string TimeText { get; } = DurationFormatter.FormatElapsed(alert.SecondOffset);
    public string RuleBadge { get; } = FormatRuleBadge(alert.RuleType);
    public string Title => Alert.Title;
    public string Message => Alert.Message;
    public string AppName => Alert.DisplayName ?? "Session";
    public bool IsWarning => Alert.RuleType != WatchdogRuleType.SessionBudgetWarning;

    public static string FormatRuleBadge(WatchdogRuleType ruleType) => ruleType switch
    {
        WatchdogRuleType.BackgroundAppSpike => "BG Spike",
        WatchdogRuleType.SessionBudgetWarning => "Budget 80%",
        WatchdogRuleType.SessionBudgetExceeded => "Budget 100%",
        WatchdogRuleType.BackgroundUploadPingKiller => "BG Upload",
        _ => "Alert",
    };
}
