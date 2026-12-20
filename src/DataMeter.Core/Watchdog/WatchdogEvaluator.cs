using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.Core.Watchdog;

public sealed class WatchdogEvaluator
{
    private readonly object _syncLock = new();
    private readonly Dictionary<string, RollingAppWindow> _spikeWindows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastSpikeAlertSecond = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UploadStreakState> _uploadStreaks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _lastUploadAlertSecond = new(StringComparer.OrdinalIgnoreCase);

    private WatchdogOptions _options;
    private int _lastEvaluatedSecond = -1;
    private bool _budgetWarningFired;
    private bool _budgetExceededFired;

    public WatchdogEvaluator(WatchdogOptions? options = null)
    {
        _options = options ?? WatchdogOptions.Default;
    }

    public WatchdogOptions Options
    {
        get
        {
            lock (_syncLock)
            {
                return _options;
            }
        }
    }

    public void UpdateOptions(WatchdogOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        lock (_syncLock)
        {
            _options = options;
        }
    }

    public void Reset()
    {
        lock (_syncLock)
        {
            _spikeWindows.Clear();
            _lastSpikeAlertSecond.Clear();
            _uploadStreaks.Clear();
            _lastUploadAlertSecond.Clear();
            _lastEvaluatedSecond = -1;
            _budgetWarningFired = false;
            _budgetExceededFired = false;
        }
    }

    public IReadOnlyList<AlertEvent> Evaluate(SecondTickSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_syncLock)
        {
            if (snapshot.State != SessionState.Running || snapshot.SecondOffset <= _lastEvaluatedSecond)
            {
                return [];
            }

            _lastEvaluatedSecond = snapshot.SecondOffset;

            List<AlertEvent>? alerts = null;
            var options = _options;
            var samples = snapshot.AppSamples;

            if (options.EnableBackgroundSpike && options.BackgroundSpikeBytes > 0 && options.BackgroundSpikeWindowSeconds > 0)
            {
                EvaluateBackgroundSpikes(snapshot, samples, options, ref alerts);
            }

            if (options.EnableSessionBudget && options.SessionBudgetBytes > 0)
            {
                EvaluateSessionBudget(snapshot, options, ref alerts);
            }

            if (options.EnableBackgroundUpload && options.BackgroundUploadBytesPerSecond > 0 && options.BackgroundUploadSustainedSeconds > 0)
            {
                EvaluateBackgroundUploads(snapshot, samples, options, ref alerts);
            }

            return alerts ?? (IReadOnlyList<AlertEvent>)[];
        }
    }

    private void EvaluateBackgroundSpikes(
        SecondTickSnapshot snapshot,
        IReadOnlyList<AppSecondSample>? samples,
        WatchdogOptions options,
        ref List<AlertEvent>? alerts)
    {
        if (samples is null || samples.Count == 0)
        {
            return;
        }

        var cutoffSecond = snapshot.SecondOffset - options.BackgroundSpikeWindowSeconds;

        foreach (var sample in samples)
        {
            if (sample.IsForeground || sample.TotalBytes <= 0)
            {
                continue;
            }

            if (!_spikeWindows.TryGetValue(sample.AppKey, out var window))
            {
                window = new RollingAppWindow();
                _spikeWindows[sample.AppKey] = window;
            }

            window.Entries.Enqueue((snapshot.SecondOffset, sample.TotalBytes));
            window.TotalBytes += sample.TotalBytes;

            while (window.Entries.Count > 0 && window.Entries.Peek().SecondOffset <= cutoffSecond)
            {
                window.TotalBytes -= window.Entries.Dequeue().Bytes;
            }

            if (window.TotalBytes < options.BackgroundSpikeBytes)
            {
                continue;
            }

            if (_lastSpikeAlertSecond.TryGetValue(sample.AppKey, out var lastAlertSec)
                && snapshot.SecondOffset - lastAlertSec < options.BackgroundSpikeCooldownSeconds)
            {
                continue;
            }

            _lastSpikeAlertSecond[sample.AppKey] = snapshot.SecondOffset;

            var amountText = ByteFormatter.FormatBytes(window.TotalBytes, options.UnitMode);
            var message = $"{sample.DisplayName} used {amountText} in the background over the last {options.BackgroundSpikeWindowSeconds}s.";

            alerts ??= [];
            alerts.Add(new AlertEvent(
                snapshot.SecondOffset,
                WatchdogRuleType.BackgroundAppSpike,
                sample.AppKey,
                sample.DisplayName,
                $"Background Spike: {sample.DisplayName}",
                message,
                window.TotalBytes,
                snapshot.TimestampUtc));
        }
    }

    private void EvaluateSessionBudget(
        SecondTickSnapshot snapshot,
        WatchdogOptions options,
        ref List<AlertEvent>? alerts)
    {
        var totalBytes = snapshot.CumulativeRxBytes + snapshot.CumulativeTxBytes;

        if (!_budgetExceededFired && totalBytes >= options.SessionBudgetBytes)
        {
            _budgetExceededFired = true;
            _budgetWarningFired = true;

            var totalText = ByteFormatter.FormatBytes(totalBytes, options.UnitMode);
            var limitText = ByteFormatter.FormatBytes(options.SessionBudgetBytes, options.UnitMode);

            alerts ??= [];
            alerts.Add(new AlertEvent(
                snapshot.SecondOffset,
                WatchdogRuleType.SessionBudgetExceeded,
                null,
                null,
                "Session Data Budget Reached",
                $"Session usage reached {totalText} (limit: {limitText}).",
                totalBytes,
                snapshot.TimestampUtc));
            return;
        }

        if (options.EnableSessionBudgetWarning
            && !_budgetWarningFired
            && options.SessionBudgetWarningRatio > 0
            && options.SessionBudgetWarningRatio < 1.0)
        {
            var warningThreshold = (long)Math.Ceiling(options.SessionBudgetBytes * options.SessionBudgetWarningRatio);
            if (totalBytes >= warningThreshold)
            {
                _budgetWarningFired = true;

                var totalText = ByteFormatter.FormatBytes(totalBytes, options.UnitMode);
                var limitText = ByteFormatter.FormatBytes(options.SessionBudgetBytes, options.UnitMode);
                var percent = (int)Math.Round(options.SessionBudgetWarningRatio * 100.0);

                alerts ??= [];
                alerts.Add(new AlertEvent(
                    snapshot.SecondOffset,
                    WatchdogRuleType.SessionBudgetWarning,
                    null,
                    null,
                    "Session Data Budget Warning",
                    $"Session usage reached {totalText} ({percent}% of {limitText} budget).",
                    totalBytes,
                    snapshot.TimestampUtc));
            }
        }
    }

    private void EvaluateBackgroundUploads(
        SecondTickSnapshot snapshot,
        IReadOnlyList<AppSecondSample>? samples,
        WatchdogOptions options,
        ref List<AlertEvent>? alerts)
    {
        HashSet<string>? qualifyingKeys = null;

        if (samples is { Count: > 0 })
        {
            foreach (var sample in samples)
            {
                if (sample.IsForeground || sample.TxBytes < options.BackgroundUploadBytesPerSecond)
                {
                    continue;
                }

                qualifyingKeys ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                qualifyingKeys.Add(sample.AppKey);

                if (!_uploadStreaks.TryGetValue(sample.AppKey, out var streak))
                {
                    streak = new UploadStreakState();
                    _uploadStreaks[sample.AppKey] = streak;
                }

                streak.Seconds++;
                streak.TotalTxBytes += sample.TxBytes;

                if (streak.Seconds < options.BackgroundUploadSustainedSeconds)
                {
                    continue;
                }

                if (_lastUploadAlertSecond.TryGetValue(sample.AppKey, out var lastAlertSec)
                    && snapshot.SecondOffset - lastAlertSec < options.BackgroundUploadCooldownSeconds)
                {
                    continue;
                }

                _lastUploadAlertSecond[sample.AppKey] = snapshot.SecondOffset;

                var avgTxBps = streak.TotalTxBytes / streak.Seconds;
                var rateText = ByteFormatter.FormatRate(avgTxBps, options.UnitMode);
                var message = $"{sample.DisplayName} sustained {rateText} background upload for {streak.Seconds}s.";

                alerts ??= [];
                alerts.Add(new AlertEvent(
                    snapshot.SecondOffset,
                    WatchdogRuleType.BackgroundUploadPingKiller,
                    sample.AppKey,
                    sample.DisplayName,
                    $"Background Upload: {sample.DisplayName}",
                    message,
                    streak.TotalTxBytes,
                    snapshot.TimestampUtc));
            }
        }

        if (_uploadStreaks.Count > 0)
        {
            List<string>? toRemove = null;
            foreach (var key in _uploadStreaks.Keys)
            {
                if (qualifyingKeys is null || !qualifyingKeys.Contains(key))
                {
                    toRemove ??= [];
                    toRemove.Add(key);
                }
            }

            if (toRemove is not null)
            {
                foreach (var key in toRemove)
                {
                    _uploadStreaks.Remove(key);
                }
            }
        }
    }

    private sealed class RollingAppWindow
    {
        public Queue<(int SecondOffset, long Bytes)> Entries { get; } = new();
        public long TotalBytes { get; set; }
    }

    private sealed class UploadStreakState
    {
        public int Seconds { get; set; }
        public long TotalTxBytes { get; set; }
    }
}
