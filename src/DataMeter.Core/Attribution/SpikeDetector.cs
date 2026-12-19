using DataMeter.Core.Models;

namespace DataMeter.Core.Attribution;

public sealed class SpikeDetector
{
    public int WindowSeconds { get; init; } = 10;
    public long MinSpikeBytes { get; init; } = 1_000_000;
    public double MedianMultiplier { get; init; } = 3.0;
    public long HighRateFloorBps { get; init; } = 500_000;

    public IReadOnlyList<SpikeEvent> Detect(IReadOnlyList<SecondTickSnapshot> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);

        var windowSize = Math.Max(1, WindowSeconds);
        if (ticks.Count == 0)
        {
            return [];
        }

        var ordered = ticks.OrderBy(t => t.SecondOffset).ToList();
        var windows = new List<(int StartIdx, int EndIdx, int StartSec, int EndSec, long TotalBytes)>();
        var activeBytes = new List<long>();

        for (var i = 0; i < ordered.Count; i++)
        {
            var startSec = ordered[i].SecondOffset;
            var endLimit = startSec + windowSize - 1;
            long sum = 0;
            var endIdx = i;

            while (endIdx < ordered.Count && ordered[endIdx].SecondOffset <= endLimit)
            {
                sum += ordered[endIdx].TickRxBytes + ordered[endIdx].TickTxBytes;
                endIdx++;
            }

            endIdx--;
            var actualEndSec = ordered[endIdx].SecondOffset;
            windows.Add((i, endIdx, startSec, actualEndSec, sum));
            if (sum > 0)
            {
                activeBytes.Add(sum);
            }
        }

        if (activeBytes.Count == 0)
        {
            return [];
        }

        activeBytes.Sort();
        var median = activeBytes[activeBytes.Count / 2];
        var threshold = Math.Max(MinSpikeBytes, (long)(median * MedianMultiplier));
        var floorWindowBytes = HighRateFloorBps * windowSize;

        // Flag windows exceeding dynamic median threshold, or sustained high-rate bursts when the whole session is hot.
        var flagged = new List<(int StartIdx, int EndIdx, int StartSec, int EndSec)>();
        foreach (var w in windows)
        {
            if (w.TotalBytes >= MinSpikeBytes && (w.TotalBytes >= threshold || w.TotalBytes >= floorWindowBytes))
            {
                flagged.Add((w.StartIdx, w.EndIdx, w.StartSec, w.EndSec));
            }
        }

        if (flagged.Count == 0)
        {
            return [];
        }

        // Merge overlapping or adjacent spike windows.
        var merged = new List<(int StartIdx, int EndIdx, int StartSec, int EndSec)>();
        var current = flagged[0];
        for (var i = 1; i < flagged.Count; i++)
        {
            var next = flagged[i];
            if (next.StartSec <= current.EndSec + 1)
            {
                current = (
                    current.StartIdx,
                    Math.Max(current.EndIdx, next.EndIdx),
                    current.StartSec,
                    Math.Max(current.EndSec, next.EndSec));
            }
            else
            {
                merged.Add(current);
                current = next;
            }
        }

        merged.Add(current);

        var spikes = new List<SpikeEvent>(merged.Count);
        foreach (var m in merged)
        {
            var slice = ordered.GetRange(m.StartIdx, m.EndIdx - m.StartIdx + 1);
            var spike = BuildSpikeEvent(slice, m.StartSec, m.EndSec);
            if (spike is not null)
            {
                spikes.Add(spike);
            }
        }

        spikes.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : a.StartSecond.CompareTo(b.StartSecond);
        });

        return spikes;
    }

    private static SpikeEvent? BuildSpikeEvent(List<SecondTickSnapshot> slice, int startSec, int endSec)
    {
        long totalRx = 0;
        long totalTx = 0;
        long peakBps = 0;

        var samplesByApp = new Dictionary<string, List<AppSecondSample>>(StringComparer.OrdinalIgnoreCase);
        var bytesByApp = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var tick in slice)
        {
            totalRx += tick.TickRxBytes;
            totalTx += tick.TickTxBytes;
            var tickTotal = tick.TickRxBytes + tick.TickTxBytes;
            if (tickTotal > peakBps)
            {
                peakBps = tickTotal;
            }

            if (tick.AppSamples is null)
            {
                continue;
            }

            foreach (var sample in tick.AppSamples)
            {
                if (!samplesByApp.TryGetValue(sample.AppKey, out var list))
                {
                    list = [];
                    samplesByApp[sample.AppKey] = list;
                }

                list.Add(sample);
                bytesByApp[sample.AppKey] = bytesByApp.GetValueOrDefault(sample.AppKey) + sample.TotalBytes;
            }
        }

        string primaryAppKey = string.Empty;
        string primaryAppName = "Unknown";
        var category = ActionCategory.ForegroundGeneral;
        string summaryLabel = $"Spike ({startSec}s–{endSec}s)";
        string? windowContext = null;
        IReadOnlyList<DomainTrafficSummary> topDomains = [];

        if (bytesByApp.Count > 0)
        {
            var topApp = bytesByApp.OrderByDescending(kv => kv.Value).First().Key;
            var topSamples = samplesByApp[topApp];
            var classification = TrafficHeuristics.ClassifyWindow(topSamples);

            primaryAppKey = topSamples[0].AppKey;
            primaryAppName = topSamples[0].DisplayName;
            category = classification.Category;
            summaryLabel = classification.SummaryLabel;
            windowContext = classification.WindowContext;
            topDomains = classification.TopDomains;
        }

        return new SpikeEvent(
            startSec,
            endSec,
            totalRx + totalTx,
            totalRx,
            totalTx,
            peakBps,
            primaryAppKey,
            primaryAppName,
            category,
            summaryLabel,
            windowContext,
            topDomains);
    }
}
