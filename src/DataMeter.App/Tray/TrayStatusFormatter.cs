using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.Tray;

public static class TrayStatusFormatter
{
    public const int MaxTooltipLength = 127;

    public static TrayState ResolveState(SessionState sessionState, bool hasUnreadAlert)
    {
        if (hasUnreadAlert)
        {
            return TrayState.Alert;
        }

        return sessionState switch
        {
            SessionState.Running => TrayState.Logging,
            SessionState.Paused => TrayState.Paused,
            _ => TrayState.Idle,
        };
    }

    public static string FormatTooltip(
        TrayState state,
        long tickRxBytes,
        long tickTxBytes,
        long totalBytes,
        ByteUnitMode unitMode = ByteUnitMode.Decimal)
    {
        var totalText = ByteFormatter.FormatBytes(totalBytes, unitMode);
        var text = state switch
        {
            TrayState.Paused => $"DataMeter — Paused · Total {totalText}",
            TrayState.Logging => $"DataMeter — Logging · ↓ {ByteFormatter.FormatRate(tickRxBytes, unitMode)} · ↑ {ByteFormatter.FormatRate(tickTxBytes, unitMode)} · Total {totalText}",
            TrayState.Alert => $"DataMeter — Alert! · ↓ {ByteFormatter.FormatRate(tickRxBytes, unitMode)} · ↑ {ByteFormatter.FormatRate(tickTxBytes, unitMode)} · Total {totalText}",
            _ => "DataMeter — Ready",
        };

        return text.Length <= MaxTooltipLength ? text : text[..MaxTooltipLength];
    }
}
