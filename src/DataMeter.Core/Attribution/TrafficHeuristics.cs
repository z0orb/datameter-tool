using DataMeter.Core.Models;

namespace DataMeter.Core.Attribution;

public sealed record TrafficClassificationResult(
    ActionCategory Category,
    AttributionConfidence Confidence,
    string SummaryLabel,
    string? WindowContext,
    IReadOnlyList<DomainTrafficSummary> TopDomains,
    long RxBytes,
    long TxBytes,
    long AvgBps,
    long PeakBps,
    double UdpRatio,
    double ForegroundRatio);

public static class TrafficHeuristics
{
    private const int MaxTopDomains = 5;

    private static readonly string[] BrowserTokens =
    [
        "thorium",
        "chrome",
        "msedge",
        "edge",
        "firefox",
        "brave",
        "opera",
        "vivaldi",
        "chromium",
        "waterfox",
        "librewolf",
    ];

    public static bool IsBrowserApp(string appKey, string displayName)
    {
        return ContainsAnyToken(appKey) || ContainsAnyToken(displayName);
    }

    public static TrafficClassificationResult ClassifyWindow(IReadOnlyList<AppSecondSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0)
        {
            throw new ArgumentException("At least one sample is required.", nameof(samples));
        }

        var first = samples[0];
        var startSec = samples[0].SecondOffset;
        var endSec = samples[^1].SecondOffset;
        var durationSec = Math.Max(1, endSec - startSec + 1);

        long tcpRx = 0;
        long tcpTx = 0;
        long udpRx = 0;
        long udpTx = 0;
        long fgBytes = 0;
        long peakBps = 0;

        var titleWeights = new Dictionary<string, long>(StringComparer.Ordinal);
        var domainMap = new Dictionary<string, (long Rx, long Tx, int Hits)>(StringComparer.Ordinal);

        foreach (var s in samples)
        {
            tcpRx += s.TcpRxBytes;
            tcpTx += s.TcpTxBytes;
            udpRx += s.UdpRxBytes;
            udpTx += s.UdpTxBytes;

            var total = s.TotalBytes;
            if (total > peakBps)
            {
                peakBps = total;
            }

            if (s.IsForeground)
            {
                fgBytes += total;
                if (!string.IsNullOrWhiteSpace(s.ForegroundWindowTitle))
                {
                    titleWeights[s.ForegroundWindowTitle] =
                        titleWeights.GetValueOrDefault(s.ForegroundWindowTitle) + Math.Max(1, total);
                }
            }

            foreach (var d in s.Domains)
            {
                var prev = domainMap.GetValueOrDefault(d.Domain);
                domainMap[d.Domain] = (prev.Rx + d.RxBytes, prev.Tx + d.TxBytes, prev.Hits + d.HitCount);
            }
        }

        var rxBytes = tcpRx + udpRx;
        var txBytes = tcpTx + udpTx;
        var totalBytes = rxBytes + txBytes;
        var udpBytes = udpRx + udpTx;

        var avgRxBps = rxBytes / durationSec;
        var avgTxBps = txBytes / durationSec;
        var avgBps = totalBytes / durationSec;

        var udpRatio = totalBytes > 0 ? (double)udpBytes / totalBytes : 0.0;
        var foregroundRatio = totalBytes > 0 ? (double)fgBytes / totalBytes : 0.0;
        var burstiness = avgBps > 0 ? (double)peakBps / avgBps : 1.0;

        var dominantTitle = GetDominantTitle(titleWeights);
        var topDomains = BuildTopDomains(domainMap);
        var isBrowser = IsBrowserApp(first.AppKey, first.DisplayName);

        var hasVideoDomain = topDomains.Any(d => DomainNormalizer.IsVideoStreamingDomain(d.Domain));
        var hasFeedDomain = topDomains.Any(d => DomainNormalizer.IsFeedOrBrowsingDomain(d.Domain));
        var hasResolvedDomain = topDomains.Any(d => d.Domain != DomainNormalizer.UnresolvedDomainKey);

        var category = DetermineCategory(
            isBrowser,
            rxBytes,
            txBytes,
            avgRxBps,
            avgTxBps,
            avgBps,
            udpRatio,
            foregroundRatio,
            burstiness,
            hasVideoDomain,
            hasFeedDomain);

        var confidence = DetermineConfidence(
            category,
            hasResolvedDomain,
            dominantTitle is not null,
            samples.Count);

        var summaryLabel = BuildSummaryLabel(
            first.DisplayName,
            category,
            dominantTitle,
            topDomains);

        return new TrafficClassificationResult(
            category,
            confidence,
            summaryLabel,
            dominantTitle,
            topDomains,
            rxBytes,
            txBytes,
            avgBps,
            peakBps,
            udpRatio,
            foregroundRatio);
    }

    public static string CategoryDisplayName(ActionCategory category) => category switch
    {
        ActionCategory.VoiceCallUdp => "Voice Call (Low-Rate UDP)",
        ActionCategory.LiveStreamVideoUdp => "Live Stream / Video Call (High-Rate UDP)",
        ActionCategory.OnlineGaming => "Online Gaming",
        ActionCategory.ForegroundBrowsingMedia => "Foreground Browsing / Media",
        ActionCategory.ForegroundVideoStreaming => "Foreground Video Streaming",
        ActionCategory.BackgroundBulkDownload => "Background Bulk Download",
        ActionCategory.BackgroundUpload => "Background Upload (Ping Risk)",
        ActionCategory.BackgroundIdleTelemetry => "Background Idle / Telemetry",
        _ => "Foreground Activity",
    };

    private static ActionCategory DetermineCategory(
        bool isBrowser,
        long rxBytes,
        long txBytes,
        long avgRxBps,
        long avgTxBps,
        long avgBps,
        double udpRatio,
        double foregroundRatio,
        double burstiness,
        bool hasVideoDomain,
        bool hasFeedDomain)
    {
        if (udpRatio >= 0.60 && (avgRxBps >= 150_000 || avgTxBps >= 150_000))
        {
            return ActionCategory.LiveStreamVideoUdp;
        }

        if (udpRatio >= 0.70
            && avgRxBps >= 1_000 && avgRxBps <= 60_000
            && avgTxBps >= 1_000 && avgTxBps <= 60_000)
        {
            return ActionCategory.VoiceCallUdp;
        }

        if (foregroundRatio < 0.20 && avgTxBps >= 50_000 && txBytes >= rxBytes * 0.5)
        {
            return ActionCategory.BackgroundUpload;
        }

        if (foregroundRatio < 0.20 && (avgRxBps >= 100_000 || rxBytes >= 5_000_000))
        {
            return ActionCategory.BackgroundBulkDownload;
        }

        if (foregroundRatio >= 0.50
            && avgRxBps >= 250_000
            && (hasVideoDomain || (!hasFeedDomain && burstiness < 2.2)))
        {
            return ActionCategory.ForegroundVideoStreaming;
        }

        if (foregroundRatio >= 0.50 && (isBrowser || avgRxBps >= 50_000))
        {
            return ActionCategory.ForegroundBrowsingMedia;
        }

        if (foregroundRatio >= 0.50
            && !isBrowser
            && avgBps >= 1_500 && avgBps <= 150_000
            && avgRxBps >= 500
            && avgTxBps >= 300
            && burstiness < 5.0)
        {
            return ActionCategory.OnlineGaming;
        }

        if (foregroundRatio < 0.20)
        {
            return ActionCategory.BackgroundIdleTelemetry;
        }

        return ActionCategory.ForegroundGeneral;
    }

    private static AttributionConfidence DetermineConfidence(
        ActionCategory category,
        bool hasResolvedDomain,
        bool hasWindowTitle,
        int sampleCount)
    {
        if (hasResolvedDomain && (hasWindowTitle || category is ActionCategory.BackgroundBulkDownload or ActionCategory.BackgroundUpload or ActionCategory.LiveStreamVideoUdp or ActionCategory.VoiceCallUdp))
        {
            return AttributionConfidence.High;
        }

        if (sampleCount >= 3 || hasResolvedDomain || hasWindowTitle)
        {
            return AttributionConfidence.Medium;
        }

        return AttributionConfidence.Low;
    }

    private static string BuildSummaryLabel(
        string displayName,
        ActionCategory category,
        string? windowContext,
        IReadOnlyList<DomainTrafficSummary> topDomains)
    {
        var categoryText = CategoryDisplayName(category);
        var parts = new List<string>(2);

        if (!string.IsNullOrWhiteSpace(windowContext))
        {
            parts.Add($"\"{windowContext}\"");
        }

        var topResolved = topDomains
            .Where(d => d.Domain != DomainNormalizer.UnresolvedDomainKey)
            .Take(2)
            .Select(d => d.Domain)
            .ToList();

        if (topResolved.Count > 0)
        {
            parts.Add(string.Join(", ", topResolved));
        }
        else if (topDomains.Count > 0 && topDomains[0].Domain == DomainNormalizer.UnresolvedDomainKey)
        {
            parts.Add(DomainNormalizer.UnresolvedDisplayLabel);
        }

        return parts.Count > 0
            ? $"{displayName} — {categoryText} ({string.Join(" · ", parts)})"
            : $"{displayName} — {categoryText}";
    }

    private static string? GetDominantTitle(Dictionary<string, long> titleWeights)
    {
        if (titleWeights.Count == 0)
        {
            return null;
        }

        string? best = null;
        long bestWeight = -1;
        foreach (var (title, weight) in titleWeights)
        {
            if (weight > bestWeight)
            {
                best = title;
                bestWeight = weight;
            }
        }

        return best;
    }

    private static List<DomainTrafficSummary> BuildTopDomains(Dictionary<string, (long Rx, long Tx, int Hits)> domainMap)
    {
        if (domainMap.Count == 0)
        {
            return [];
        }

        var list = new List<DomainTrafficSummary>(domainMap.Count);
        foreach (var (domain, data) in domainMap)
        {
            list.Add(new DomainTrafficSummary(
                domain,
                DomainNormalizer.FormatDisplayLabel(domain),
                data.Rx,
                data.Tx,
                data.Hits));
        }

        list.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : string.Compare(a.Domain, b.Domain, StringComparison.Ordinal);
        });

        if (list.Count > MaxTopDomains)
        {
            list.RemoveRange(MaxTopDomains, list.Count - MaxTopDomains);
        }

        return list;
    }

    private static bool ContainsAnyToken(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        foreach (var token in BrowserTokens)
        {
            if (value.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
