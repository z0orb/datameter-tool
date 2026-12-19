using DataMeter.Core.Models;

namespace DataMeter.Core.Attribution;

public sealed class ActionClassifier
{
    public const int DefaultMaxGapSeconds = 5;
    public const int DefaultSubWindowSeconds = 8;

    private readonly SpikeDetector _spikeDetector;
    private readonly int _maxGapSeconds;
    private readonly int _subWindowSeconds;

    public ActionClassifier(
        SpikeDetector? spikeDetector = null,
        int maxGapSeconds = DefaultMaxGapSeconds,
        int subWindowSeconds = DefaultSubWindowSeconds)
    {
        _spikeDetector = spikeDetector ?? new SpikeDetector();
        _maxGapSeconds = Math.Max(0, maxGapSeconds);
        _subWindowSeconds = Math.Max(3, subWindowSeconds);
    }

    public AttributionReport Classify(IReadOnlyList<SecondTickSnapshot> ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);

        if (ticks.Count == 0)
        {
            return new AttributionReport([], []);
        }

        var samplesByApp = new Dictionary<string, List<AppSecondSample>>(StringComparer.OrdinalIgnoreCase);
        foreach (var tick in ticks)
        {
            if (tick.AppSamples is null)
            {
                continue;
            }

            foreach (var sample in tick.AppSamples)
            {
                if (sample.TotalBytes <= 0)
                {
                    continue;
                }

                if (!samplesByApp.TryGetValue(sample.AppKey, out var list))
                {
                    list = [];
                    samplesByApp[sample.AppKey] = list;
                }

                list.Add(sample);
            }
        }

        var actions = new List<ActionSegment>();
        foreach (var appSamples in samplesByApp.Values)
        {
            appSamples.Sort(static (a, b) => a.SecondOffset.CompareTo(b.SecondOffset));
            var runs = SplitIntoContiguousRuns(appSamples);

            foreach (var run in runs)
            {
                actions.AddRange(SegmentRunByBehavior(run));
            }
        }

        actions.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : a.StartSecond.CompareTo(b.StartSecond);
        });

        var spikes = _spikeDetector.Detect(ticks);
        return new AttributionReport(actions, spikes);
    }

    private List<List<AppSecondSample>> SplitIntoContiguousRuns(List<AppSecondSample> samples)
    {
        var runs = new List<List<AppSecondSample>>();
        if (samples.Count == 0)
        {
            return runs;
        }

        var currentRun = new List<AppSecondSample> { samples[0] };
        for (var i = 1; i < samples.Count; i++)
        {
            var prev = samples[i - 1];
            var curr = samples[i];
            if (curr.SecondOffset - prev.SecondOffset <= _maxGapSeconds)
            {
                currentRun.Add(curr);
            }
            else
            {
                runs.Add(currentRun);
                currentRun = [curr];
            }
        }

        runs.Add(currentRun);
        return runs;
    }

    private List<ActionSegment> SegmentRunByBehavior(List<AppSecondSample> run)
    {
        if (run.Count < _subWindowSeconds * 2)
        {
            return [BuildSegment(run)];
        }

        // Split long runs into sub-windows to catch regime changes (e.g., Discord voice -> watching stream).
        var chunks = new List<(ActionCategory Category, List<AppSecondSample> Samples)>();
        for (var i = 0; i < run.Count; i += _subWindowSeconds)
        {
            var count = Math.Min(_subWindowSeconds, run.Count - i);
            var chunk = run.GetRange(i, count);

            // Fold tiny trailing tail into the previous chunk so it doesn't distort classification.
            if (count < 3 && chunks.Count > 0)
            {
                chunks[^1].Samples.AddRange(chunk);
                break;
            }

            var classification = TrafficHeuristics.ClassifyWindow(chunk);
            chunks.Add((classification.Category, chunk));
        }

        var merged = new List<List<AppSecondSample>>();
        var currentCategory = chunks[0].Category;
        var currentSamples = new List<AppSecondSample>(chunks[0].Samples);

        for (var i = 1; i < chunks.Count; i++)
        {
            if (chunks[i].Category == currentCategory)
            {
                currentSamples.AddRange(chunks[i].Samples);
            }
            else
            {
                merged.Add(currentSamples);
                currentCategory = chunks[i].Category;
                currentSamples = new List<AppSecondSample>(chunks[i].Samples);
            }
        }

        merged.Add(currentSamples);

        var result = new List<ActionSegment>(merged.Count);
        foreach (var segmentSamples in merged)
        {
            result.Add(BuildSegment(segmentSamples));
        }

        return result;
    }

    private static ActionSegment BuildSegment(List<AppSecondSample> samples)
    {
        var first = samples[0];
        var last = samples[^1];
        var classification = TrafficHeuristics.ClassifyWindow(samples);

        return new ActionSegment(
            first.AppKey,
            first.DisplayName,
            classification.Category,
            classification.SummaryLabel,
            classification.WindowContext,
            classification.TopDomains,
            first.SecondOffset,
            last.SecondOffset,
            classification.RxBytes,
            classification.TxBytes,
            classification.AvgBps,
            classification.PeakBps,
            classification.UdpRatio,
            classification.ForegroundRatio,
            classification.Confidence);
    }
}
