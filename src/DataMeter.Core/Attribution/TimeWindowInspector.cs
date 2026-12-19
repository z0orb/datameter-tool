using DataMeter.Core.Models;

namespace DataMeter.Core.Attribution;

public sealed record WindowAppContributor(
    string AppKey,
    string DisplayName,
    bool IsService,
    long RxBytes,
    long TxBytes,
    long TcpBytes,
    long UdpBytes,
    double SharePercent)
{
    public long TotalBytes => RxBytes + TxBytes;
}

public sealed record TimeWindowInspectionResult(
    int StartSecond,
    int EndSecond,
    long TotalRxBytes,
    long TotalTxBytes,
    long PeakBps,
    IReadOnlyList<WindowAppContributor> Contributors,
    IReadOnlyList<string> ForegroundTitles,
    IReadOnlyList<ActionSegment> OverlappingActions,
    IReadOnlyList<DomainTrafficSummary> TopDomains)
{
    public int DurationSeconds => Math.Max(1, EndSecond - StartSecond + 1);
    public long TotalBytes => TotalRxBytes + TotalTxBytes;
}

public static class TimeWindowInspector
{
    public static TimeWindowInspectionResult Inspect(SessionReport report, int startSecond, int endSecond)
    {
        ArgumentNullException.ThrowIfNull(report);

        var maxSecond = report.Timeline.Count > 0
            ? report.Timeline[^1].SecondOffset
            : Math.Max(1, report.Session.ActiveSeconds);

        var rawStart = Math.Min(startSecond, endSecond);
        var rawEnd = Math.Max(startSecond, endSecond);
        var clampedStart = Math.Clamp(rawStart, 1, Math.Max(1, maxSecond));
        var clampedEnd = Math.Clamp(rawEnd, clampedStart, Math.Max(1, maxSecond));

        var appsByKey = report.Apps.ToDictionary(static a => a.AppKey, StringComparer.OrdinalIgnoreCase);

        long totalRx = 0;
        long totalTx = 0;
        long peakBps = 0;
        var foregroundTitles = new List<string>();
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in report.Timeline)
        {
            if (entry.SecondOffset < clampedStart || entry.SecondOffset > clampedEnd)
            {
                continue;
            }

            totalRx += entry.RxBytes;
            totalTx += entry.TxBytes;
            if (entry.TotalBytes > peakBps)
            {
                peakBps = entry.TotalBytes;
            }

            if (!string.IsNullOrWhiteSpace(entry.ForegroundTitle))
            {
                var label = entry.ForegroundAppKey is not null
                    && appsByKey.TryGetValue(entry.ForegroundAppKey, out var fgApp)
                    ? $"{fgApp.DisplayName}: {entry.ForegroundTitle}"
                    : entry.ForegroundTitle;

                if (seenTitles.Add(label))
                {
                    foregroundTitles.Add(label);
                }
            }
        }

        var contributorsByKey = new Dictionary<string, ContributorAccumulator>(StringComparer.OrdinalIgnoreCase);
        foreach (var sample in report.AppSamples)
        {
            if (sample.SecondOffset < clampedStart || sample.SecondOffset > clampedEnd)
            {
                continue;
            }

            if (!contributorsByKey.TryGetValue(sample.AppKey, out var acc))
            {
                appsByKey.TryGetValue(sample.AppKey, out var appInfo);
                acc = new ContributorAccumulator(
                    sample.AppKey,
                    appInfo?.DisplayName ?? sample.AppKey,
                    appInfo?.IsService ?? false);
                contributorsByKey[sample.AppKey] = acc;
            }

            acc.RxBytes += sample.RxBytes;
            acc.TxBytes += sample.TxBytes;
            acc.TcpBytes += sample.TcpBytes;
            acc.UdpBytes += sample.UdpBytes;
        }

        var sampleSum = contributorsByKey.Values.Sum(static c => c.RxBytes + c.TxBytes);
        var shareDenominator = sampleSum > 0 ? sampleSum : Math.Max(1, totalRx + totalTx);

        var contributors = contributorsByKey.Values
            .Select(c => new WindowAppContributor(
                c.AppKey,
                c.DisplayName,
                c.IsService,
                c.RxBytes,
                c.TxBytes,
                c.TcpBytes,
                c.UdpBytes,
                Math.Round((c.RxBytes + c.TxBytes) * 100.0 / shareDenominator, 1)))
            .OrderByDescending(static c => c.TotalBytes)
            .ThenBy(static c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var overlappingActions = report.TopActions
            .Where(a => a.StartSecond <= clampedEnd && a.EndSecond >= clampedStart)
            .OrderByDescending(static a => a.TotalBytes)
            .ThenBy(static a => a.StartSecond)
            .ToList();

        var domainMap = new Dictionary<string, DomainAccumulator>(StringComparer.OrdinalIgnoreCase);
        foreach (var action in overlappingActions)
        {
            foreach (var d in action.TopDomains)
            {
                AddDomain(domainMap, d);
            }
        }

        // Fall back to contributing apps' top domains if overlapping actions had none.
        if (domainMap.Count == 0)
        {
            foreach (var contributor in contributors)
            {
                if (!appsByKey.TryGetValue(contributor.AppKey, out var appInfo))
                {
                    continue;
                }

                foreach (var d in appInfo.Domains)
                {
                    AddDomain(domainMap, d);
                }
            }
        }

        var topDomains = domainMap.Values
            .Select(static d => new DomainTrafficSummary(d.Domain, d.DisplayLabel, d.RxBytes, d.TxBytes, d.HitCount))
            .OrderByDescending(static d => d.TotalBytes)
            .ThenBy(static d => d.Domain, StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();

        return new TimeWindowInspectionResult(
            clampedStart,
            clampedEnd,
            totalRx,
            totalTx,
            peakBps,
            contributors,
            foregroundTitles,
            overlappingActions,
            topDomains);
    }

    private static void AddDomain(Dictionary<string, DomainAccumulator> map, DomainTrafficSummary domain)
    {
        if (!map.TryGetValue(domain.Domain, out var acc))
        {
            acc = new DomainAccumulator(domain.Domain, domain.DisplayLabel);
            map[domain.Domain] = acc;
        }

        acc.RxBytes += domain.RxBytes;
        acc.TxBytes += domain.TxBytes;
        acc.HitCount += domain.HitCount;
    }

    private sealed class ContributorAccumulator(string appKey, string displayName, bool isService)
    {
        public string AppKey { get; } = appKey;
        public string DisplayName { get; } = displayName;
        public bool IsService { get; } = isService;
        public long RxBytes { get; set; }
        public long TxBytes { get; set; }
        public long TcpBytes { get; set; }
        public long UdpBytes { get; set; }
    }

    private sealed class DomainAccumulator(string domain, string displayLabel)
    {
        public string Domain { get; } = domain;
        public string DisplayLabel { get; } = displayLabel;
        public long RxBytes { get; set; }
        public long TxBytes { get; set; }
        public int HitCount { get; set; }
    }
}
