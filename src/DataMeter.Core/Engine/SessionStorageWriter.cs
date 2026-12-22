using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Core.Engine;

public sealed class SessionStorageWriter : IDisposable
{
    public const int DefaultBatchSize = 5;
    public const long SparseSampleMinBytes = 1024;

    private readonly ISessionRepository? _repository;
    private readonly ActionClassifier _actionClassifier;
    private readonly int _batchSize;
    private readonly object _syncLock = new();

    private readonly List<SecondTickSnapshot> _allTicks = [];
    private readonly List<SecondTickSnapshot> _pendingBatch = [];
    private readonly List<SessionAlertRecord> _recordedAlerts = [];

    private long? _activeSessionId;
    private SessionMetadata? _activeMetadata;
    private SecondTickSnapshot? _lastFullSnapshot;
    private Task _flushChain = Task.CompletedTask;
    private bool _disposed;

    public SessionStorageWriter(
        ISessionRepository? repository = null,
        ActionClassifier? actionClassifier = null,
        int batchSize = DefaultBatchSize)
    {
        _repository = repository;
        _actionClassifier = actionClassifier ?? new ActionClassifier();
        _batchSize = Math.Max(1, batchSize);
    }

    public long? ActiveSessionId
    {
        get
        {
            lock (_syncLock)
            {
                return _activeSessionId;
            }
        }
    }

    public void BeginSession(SessionMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        long? sessionId = null;
        if (_repository is not null)
        {
            sessionId = _repository.CreateSession(metadata);
        }

        lock (_syncLock)
        {
            _allTicks.Clear();
            _pendingBatch.Clear();
            _recordedAlerts.Clear();
            _activeMetadata = metadata;
            _activeSessionId = sessionId;
            _lastFullSnapshot = null;
        }
    }

    public void RecordTick(SecondTickSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        List<SecondTickSnapshot>? batchToFlush = null;
        long? sessionId;

        lock (_syncLock)
        {
            // Keep compact ticks for post-session classification; only the final tick needs full Apps lists.
            _lastFullSnapshot = snapshot;
            var compact = snapshot.Apps.Count > 0 ? snapshot with { Apps = [] } : snapshot;
            _allTicks.Add(compact);
            _pendingBatch.Add(snapshot);
            sessionId = _activeSessionId;

            if (_repository is not null && sessionId.HasValue && _pendingBatch.Count >= _batchSize)
            {
                batchToFlush = [.. _pendingBatch];
                _pendingBatch.Clear();
                var targetSessionId = sessionId.Value;
                var prevTask = _flushChain;
                _flushChain = prevTask.ContinueWith(
                    _ =>
                    {
                        try
                        {
                            _repository.FlushBatch(targetSessionId, batchToFlush);
                        }
                        catch
                        {
                            // Swallow transient background flush errors; remaining ticks stay recoverable on Stop.
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
            }
        }
    }

    public void RecordAlert(AlertEvent alert)
    {
        ArgumentNullException.ThrowIfNull(alert);

        var record = alert.ToSessionAlertRecord();
        lock (_syncLock)
        {
            _recordedAlerts.Add(record);
            if (_repository is not null && _activeSessionId.HasValue)
            {
                var targetSessionId = _activeSessionId.Value;
                var prevTask = _flushChain;
                _flushChain = prevTask.ContinueWith(
                    _ =>
                    {
                        try
                        {
                            _repository.RecordAlerts(targetSessionId, [record]);
                        }
                        catch
                        {
                            // Swallow transient background alert persistence errors.
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
            }
        }
    }

    public void AbortSession()
    {
        Task flushToWait;
        long? sessionId;

        lock (_syncLock)
        {
            flushToWait = _flushChain;
            sessionId = _activeSessionId;

            _allTicks.Clear();
            _pendingBatch.Clear();
            _recordedAlerts.Clear();
            _activeSessionId = null;
            _activeMetadata = null;
            _lastFullSnapshot = null;
        }

        try
        {
            flushToWait.GetAwaiter().GetResult();
        }
        catch
        {
            // Best-effort wait before deleting the aborted session row.
        }

        if (_repository is not null && sessionId.HasValue)
        {
            try
            {
                _repository.DeleteSession(sessionId.Value);
            }
            catch
            {
                // Never mask the original startup failure when cleaning up an aborted session.
            }
        }
    }

    public SessionReport CompleteSession(DateTimeOffset endedAtUtc, SessionMetadata? fallbackMetadata = null)
    {
        Task flushToWait;
        List<SecondTickSnapshot> allTicksCopy;
        List<SecondTickSnapshot> remainingBatch;
        List<SessionAlertRecord> alertsCopy;
        SecondTickSnapshot? lastFullSnapshot;
        long? sessionId;
        SessionMetadata metadata;

        lock (_syncLock)
        {
            flushToWait = _flushChain;
            allTicksCopy = [.. _allTicks];
            remainingBatch = [.. _pendingBatch];
            alertsCopy = [.. _recordedAlerts];
            lastFullSnapshot = _lastFullSnapshot;
            sessionId = _activeSessionId;
            metadata = _activeMetadata ?? fallbackMetadata ?? new SessionMetadata(
                endedAtUtc,
                AdapterSelectionMode.AllInternetAdapters,
                null,
                "All Internet Adapters",
                AdapterKind.Other,
                false);

            _allTicks.Clear();
            _pendingBatch.Clear();
            _recordedAlerts.Clear();
            _activeSessionId = null;
            _activeMetadata = null;
            _lastFullSnapshot = null;
        }

        // Wait for any in-flight batched write before performing the final commit.
        try
        {
            flushToWait.GetAwaiter().GetResult();
        }
        catch
        {
            // Continue with final completion so the user still gets a full Stop Report.
        }

        var attribution = _actionClassifier.Classify(allTicksCopy);

        if (_repository is not null && sessionId.HasValue)
        {
            _repository.CompleteSession(sessionId.Value, endedAtUtc, remainingBatch, attribution);
            var persisted = _repository.GetSessionReport(sessionId.Value);
            if (persisted is not null)
            {
                return persisted;
            }
        }

        return BuildInMemoryReport(metadata, endedAtUtc, allTicksCopy, lastFullSnapshot, attribution, alertsCopy);
    }

    public void Dispose()
    {
        Task toWait;
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            toWait = _flushChain;
        }

        try
        {
            toWait.Wait(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // Ignore shutdown errors.
        }
    }

    private static SessionReport BuildInMemoryReport(
        SessionMetadata metadata,
        DateTimeOffset endedAtUtc,
        List<SecondTickSnapshot> ticks,
        SecondTickSnapshot? lastFullSnapshot,
        AttributionReport attribution,
        IReadOnlyList<SessionAlertRecord> alerts)
    {
        var lastTick = lastFullSnapshot ?? (ticks.Count > 0 ? ticks[^1] : null);
        var activeSeconds = lastTick?.SecondOffset ?? 0;
        var totalRx = lastTick?.CumulativeRxBytes ?? 0;
        var totalTx = lastTick?.CumulativeTxBytes ?? 0;
        var apps = lastFullSnapshot?.Apps ?? lastTick?.Apps ?? [];

        var session = new SessionRecord(
            Id: 0,
            StartedAtUtc: metadata.StartedAtUtc,
            EndedAtUtc: endedAtUtc,
            ActiveSeconds: activeSeconds,
            AdapterMode: metadata.AdapterMode,
            AdapterId: metadata.AdapterId,
            AdapterName: metadata.AdapterName,
            AdapterKind: metadata.AdapterKind,
            WasMetered: metadata.WasMetered,
            TotalRxBytes: totalRx,
            TotalTxBytes: totalTx,
            Status: SessionStatus.Completed,
            Note: string.Empty,
            TopAppName: apps.Count > 0 ? apps[0].DisplayName : null);

        var timeline = new List<SessionTimelineEntry>(ticks.Count);
        var samples = new List<SessionAppSampleRecord>();

        foreach (var tick in ticks)
        {
            string? topAppKey = null;
            if (tick.AppSamples is { Count: > 0 })
            {
                topAppKey = tick.AppSamples[0].AppKey;
                foreach (var sample in tick.AppSamples)
                {
                    if (sample.TotalBytes >= SparseSampleMinBytes)
                    {
                        samples.Add(new SessionAppSampleRecord(
                            tick.SecondOffset,
                            sample.AppKey,
                            sample.RxBytes,
                            sample.TxBytes,
                            sample.UdpRxBytes + sample.UdpTxBytes,
                            sample.TcpRxBytes + sample.TcpTxBytes));
                    }
                }
            }

            timeline.Add(new SessionTimelineEntry(
                tick.SecondOffset,
                tick.TickRxBytes,
                tick.TickTxBytes,
                topAppKey,
                tick.ForegroundAppKey,
                tick.ForegroundWindowTitle));
        }

        return new SessionReport(
            session,
            apps,
            timeline,
            samples,
            attribution.TopActions,
            attribution.Spikes,
            alerts);
    }
}
