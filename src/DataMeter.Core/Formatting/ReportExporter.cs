using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataMeter.Core.Models;

namespace DataMeter.Core.Formatting;

public static class ReportExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ExportMarkdown(SessionReport report, ByteUnitMode unitMode = ByteUnitMode.Decimal)
    {
        ArgumentNullException.ThrowIfNull(report);

        var s = report.Session;
        var totalBytes = Math.Max(1, s.TotalBytes);
        var sb = new StringBuilder();

        sb.AppendLine("# DataMeter Session Report");
        sb.AppendLine();
        sb.AppendLine($"- **Started (UTC):** {s.StartedAtUtc:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"- **Status:** {s.Status}");
        sb.AppendLine($"- **Duration:** {DurationFormatter.FormatElapsed(s.ActiveSeconds)}");
        sb.AppendLine($"- **Adapter:** {s.AdapterName} ({(s.WasMetered ? "Metered" : "Unmetered / Unknown")})");
        sb.AppendLine($"- **Total:** {ByteFormatter.FormatBytes(s.TotalBytes, unitMode)} (Down: {ByteFormatter.FormatBytes(s.TotalRxBytes, unitMode)} · Up: {ByteFormatter.FormatBytes(s.TotalTxBytes, unitMode)})");
        sb.AppendLine($"- **Peak Rate:** {ByteFormatter.FormatRate(report.PeakTotalBps, unitMode)}");
        if (!string.IsNullOrWhiteSpace(s.Note))
        {
            sb.AppendLine($"- **Note:** {s.Note.Trim()}");
        }

        if (report.TopActions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## What Dealt the Biggest Blow");
            sb.AppendLine();
            sb.AppendLine("| # | App | Action | Context / Domains | Window | Total | Share |");
            sb.AppendLine("|---:|---|---|---|---|---:|---:|");

            for (var i = 0; i < report.TopActions.Count; i++)
            {
                var action = report.TopActions[i];
                var share = action.TotalBytes * 100.0 / totalBytes;
                var contextParts = new List<string>();
                if (!string.IsNullOrWhiteSpace(action.WindowContext))
                {
                    contextParts.Add(action.WindowContext);
                }

                if (action.TopDomains.Count > 0)
                {
                    contextParts.Add(string.Join(", ", action.TopDomains.Take(3).Select(static d => d.DisplayLabel)));
                }

                var context = contextParts.Count > 0 ? EscapeMarkdownCell(string.Join(" · ", contextParts)) : "—";
                var window = $"{DurationFormatter.FormatElapsed(action.StartSecond)}–{DurationFormatter.FormatElapsed(action.EndSecond)}";

                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "| {0} | {1} | {2} | {3} | {4} | {5} | {6:0.0}% |",
                    i + 1,
                    EscapeMarkdownCell(action.DisplayName),
                    EscapeMarkdownCell(action.SummaryLabel),
                    context,
                    window,
                    ByteFormatter.FormatBytes(action.TotalBytes, unitMode),
                    share));
            }
        }

        if (report.Spikes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Detected Spikes");
            sb.AppendLine();
            foreach (var spike in report.Spikes)
            {
                var window = $"{DurationFormatter.FormatElapsed(spike.StartSecond)}–{DurationFormatter.FormatElapsed(spike.EndSecond)}";
                sb.AppendLine($"- **{window}** · {ByteFormatter.FormatBytes(spike.TotalBytes, unitMode)} · {spike.PrimaryAppName} ({spike.SummaryLabel})");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Application Breakdown");
        sb.AppendLine();
        sb.AppendLine("| Application | Down | Up | Total | Peak Rate | Share | FG / BG | Top Domains |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---|---|");

        foreach (var app in report.Apps)
        {
            var share = app.TotalBytes * 100.0 / totalBytes;
            var peak = Math.Max(app.PeakRxBps, app.PeakTxBps);
            var fgTotal = app.ForegroundBytes + app.BackgroundBytes;
            var fgPct = fgTotal > 0 ? app.ForegroundBytes * 100.0 / fgTotal : 0;
            var domains = app.Domains.Count > 0
                ? EscapeMarkdownCell(string.Join(", ", app.Domains.Take(3).Select(static d => d.DisplayLabel)))
                : "—";

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "| {0} | {1} | {2} | {3} | {4} | {5:0.0}% | {6:0}% / {7:0}% | {8} |",
                EscapeMarkdownCell(app.DisplayName),
                ByteFormatter.FormatBytes(app.RxBytes, unitMode),
                ByteFormatter.FormatBytes(app.TxBytes, unitMode),
                ByteFormatter.FormatBytes(app.TotalBytes, unitMode),
                ByteFormatter.FormatRate(peak, unitMode),
                share,
                fgPct,
                100 - fgPct,
                domains));
        }

        return sb.ToString();
    }

    public static string ExportCsv(SessionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var totalBytes = Math.Max(1, report.Session.TotalBytes);
        var sb = new StringBuilder();
        sb.AppendLine("AppKey,DisplayName,IsService,RxBytes,TxBytes,TotalBytes,SharePercent,PeakRxBps,PeakTxBps,TcpBytes,UdpBytes,ForegroundBytes,BackgroundBytes,TopDomains");

        foreach (var app in report.Apps)
        {
            var share = app.TotalBytes * 100.0 / totalBytes;
            var topDomains = string.Join("; ", app.Domains.Take(5).Select(static d => d.Domain));

            sb.AppendLine(string.Join(",",
                EscapeCsv(app.AppKey),
                EscapeCsv(app.DisplayName),
                app.IsService ? "true" : "false",
                app.RxBytes.ToString(CultureInfo.InvariantCulture),
                app.TxBytes.ToString(CultureInfo.InvariantCulture),
                app.TotalBytes.ToString(CultureInfo.InvariantCulture),
                share.ToString("0.00", CultureInfo.InvariantCulture),
                app.PeakRxBps.ToString(CultureInfo.InvariantCulture),
                app.PeakTxBps.ToString(CultureInfo.InvariantCulture),
                (app.TcpRxBytes + app.TcpTxBytes).ToString(CultureInfo.InvariantCulture),
                (app.UdpRxBytes + app.UdpTxBytes).ToString(CultureInfo.InvariantCulture),
                app.ForegroundBytes.ToString(CultureInfo.InvariantCulture),
                app.BackgroundBytes.ToString(CultureInfo.InvariantCulture),
                EscapeCsv(topDomains)));
        }

        return sb.ToString();
    }

    public static string ExportJson(SessionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return JsonSerializer.Serialize(report, JsonOptions);
    }

    private static string EscapeMarkdownCell(string value)
    {
        return value.Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }
}
