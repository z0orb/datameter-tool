using System.IO;
using System.Windows.Media;
using DataMeter.App.Services;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;

namespace DataMeter.Tests.TestDoubles;

public sealed class StubClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
    public long TimestampTicks { get; set; } = 1;

    public void Advance(TimeSpan delta)
    {
        UtcNow = UtcNow.Add(delta);
        TimestampTicks += delta.Ticks;
    }
}

public sealed class DummyAppIconProvider : IAppIconProvider
{
    public ImageSource? GetIcon(string executablePath) => null;
}

public sealed class ImmediateUiDispatcher : IUiDispatcher
{
    public void Invoke(Action action) => action();
}

public sealed class SettingsLauncherSpy : ISystemSettingsLauncher
{
    public List<string> OpenedUris { get; } = [];
    public string? LastUri => OpenedUris.Count > 0 ? OpenedUris[^1] : null;

    public void OpenUri(string uri) => OpenedUris.Add(uri);
}

public sealed class StubWindowTitleMonitor : IWindowTitleMonitor
{
    public WindowTitlePrivacyMode PrivacyMode { get; set; } = WindowTitlePrivacyMode.Full;
    public WindowSample? Current { get; set; }
    public Exception? ThrowOnRead { get; set; }

    public WindowSample? GetForegroundWindow()
    {
        if (ThrowOnRead is not null)
        {
            throw ThrowOnRead;
        }

        return Current;
    }
}

public sealed class StubDnsCacheWarmStarter : IDnsCacheWarmStarter
{
    public IReadOnlyList<DnsRecord> RecordsToReturn { get; set; } = [];
    public Exception? ThrowOnRead { get; set; }
    public int CallCount { get; private set; }

    public IReadOnlyList<DnsRecord> ReadLocalCache()
    {
        CallCount++;
        if (ThrowOnRead is not null)
        {
            throw ThrowOnRead;
        }

        return RecordsToReturn;
    }
}

public sealed class FakeCaptureSource : INetworkCaptureSource
{
    public event Action<TrafficEvent>? TrafficReceived;
    public long DroppedEventCount { get; set; }
    public bool IsRunning { get; private set; }
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }
    public Exception? StartException { get; set; }

    public void Start()
    {
        StartCalls++;
        if (StartException is not null)
        {
            throw StartException;
        }

        IsRunning = true;
    }

    public void Stop()
    {
        StopCalls++;
        IsRunning = false;
    }

    public void Dispose() => Stop();

    public void Emit(TrafficEvent trafficEvent)
    {
        TrafficReceived?.Invoke(trafficEvent);
    }

    public void Emit(
        long timestampTicks,
        int processId,
        TransportProtocol protocol,
        TrafficDirection direction,
        int byteCount,
        IpAddressKey localAddress,
        IpAddressKey remoteAddress,
        ushort localPort = 50000,
        ushort remotePort = 443)
    {
        TrafficReceived?.Invoke(new TrafficEvent(
            timestampTicks,
            processId,
            protocol,
            direction,
            byteCount,
            localAddress,
            localPort,
            remoteAddress,
            remotePort));
    }
}

public sealed class FakeProcessMonitor : IProcessMonitor
{
    public event Action<ProcessLifecycleEvent>? ProcessEventReceived;
    public bool IsRunning { get; private set; }
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }
    public Exception? StartException { get; set; }

    public void Start()
    {
        StartCalls++;
        if (StartException is not null)
        {
            throw StartException;
        }

        IsRunning = true;
    }

    public void Stop()
    {
        StopCalls++;
        IsRunning = false;
    }

    public void Dispose() => Stop();

    public void Emit(ProcessLifecycleEvent lifecycleEvent)
    {
        ProcessEventReceived?.Invoke(lifecycleEvent);
    }
}

public sealed class FakeDnsMonitor : IDnsMonitor
{
    public event Action<DnsRecord>? DnsRecordReceived;
    public bool IsRunning { get; private set; }
    public int StartCalls { get; private set; }
    public int StopCalls { get; private set; }
    public Exception? StartException { get; set; }

    public void Start()
    {
        StartCalls++;
        if (StartException is not null)
        {
            throw StartException;
        }

        IsRunning = true;
    }

    public void Stop()
    {
        StopCalls++;
        IsRunning = false;
    }

    public void Dispose() => Stop();

    public void Emit(DnsRecord record)
    {
        DnsRecordReceived?.Invoke(record);
    }
}

public sealed class FakeMetadataResolver : IProcessMetadataResolver
{
    private readonly Dictionary<int, ProcessMetadata> _entries = [];

    public void Register(
        int pid,
        string exePath,
        string displayName,
        long startTimeTicks = 0,
        bool isService = false,
        IReadOnlyList<string>? services = null)
    {
        var processName = string.IsNullOrEmpty(exePath)
            ? displayName
            : Path.GetFileNameWithoutExtension(exePath);

        _entries[pid] = new ProcessMetadata(
            pid,
            startTimeTicks,
            exePath,
            processName,
            displayName,
            isService,
            services ?? []);
    }

    public void Register(ProcessMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        _entries[metadata.ProcessId] = metadata;
    }

    public ProcessMetadata Resolve(int processId, long startTimeTicks, string? fallbackImageName = null)
    {
        if (_entries.TryGetValue(processId, out var metadata))
        {
            return metadata;
        }

        return new ProcessMetadata(
            processId,
            startTimeTicks,
            $@"C:\Apps\app{processId}.exe",
            fallbackImageName ?? $"app{processId}",
            $"App {processId}",
            false,
            []);
    }

    public void Evict(int processId) => _entries.Remove(processId);
}

public sealed class FakeAdapterMonitor(IReadOnlyList<AdapterInfo> initial) : IAdapterMonitor
{
    public event Action<IReadOnlyList<AdapterInfo>>? AdaptersChanged;
    public IReadOnlyList<AdapterInfo> CurrentAdapters { get; private set; } = initial;
    public int RefreshCalls { get; private set; }

    public IReadOnlyList<AdapterInfo> Refresh()
    {
        RefreshCalls++;
        AdaptersChanged?.Invoke(CurrentAdapters);
        return CurrentAdapters;
    }

    public void PushAdapters(IReadOnlyList<AdapterInfo> adapters)
    {
        CurrentAdapters = adapters;
        AdaptersChanged?.Invoke(adapters);
    }

    public void Dispose()
    {
    }
}

public sealed class FakeSessionRepository : ISessionRepository
{
    private readonly object _sync = new();
    private readonly Dictionary<long, StoredSession> _sessions = [];
    private long _nextId = 1;

    public Exception? FlushException { get; set; }
    public Exception? RecoverException { get; set; }
    public Action<long, IReadOnlyList<SecondTickSnapshot>>? OnFlushBatch { get; set; }
    public List<IReadOnlyList<SecondTickSnapshot>> FlushedBatches { get; } = [];
    public List<SessionAlertRecord> RecordedAlerts { get; } = [];
    public int CompleteCalls { get; private set; }

    public void Initialize()
    {
    }

    public void SeedReport(SessionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_sync)
        {
            var id = report.Session.Id;
            if (id >= _nextId)
            {
                _nextId = id + 1;
            }

            _sessions[id] = new StoredSession(report.Session, report);
        }
    }

    public IReadOnlyList<SessionRecord> RecoverInterruptedSessions(DateTimeOffset recoveredAtUtc)
    {
        if (RecoverException is not null)
        {
            throw RecoverException;
        }

        lock (_sync)
        {
            var recovered = new List<SessionRecord>();
            foreach (var (id, stored) in _sessions.ToList())
            {
                if (stored.Record.Status == SessionStatus.Active)
                {
                    var updatedRecord = stored.Record with
                    {
                        Status = SessionStatus.Recovered,
                        EndedAtUtc = recoveredAtUtc,
                    };
                    var updatedReport = stored.Report with { Session = updatedRecord };
                    _sessions[id] = new StoredSession(updatedRecord, updatedReport);
                    recovered.Add(updatedRecord);
                }
            }

            return recovered;
        }
    }

    public long CreateSession(SessionMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        lock (_sync)
        {
            var id = _nextId++;
            var record = new SessionRecord(
                id,
                metadata.StartedAtUtc,
                null,
                0,
                metadata.AdapterMode,
                metadata.AdapterId,
                metadata.AdapterName,
                metadata.AdapterKind,
                metadata.WasMetered,
                0,
                0,
                SessionStatus.Active,
                string.Empty,
                null);
            var report = new SessionReport(record, [], [], [], [], [], []);
            _sessions[id] = new StoredSession(record, report);
            return id;
        }
    }

    public void FlushBatch(long sessionId, IReadOnlyList<SecondTickSnapshot> ticks)
    {
        OnFlushBatch?.Invoke(sessionId, ticks);
        if (FlushException is not null)
        {
            throw FlushException;
        }

        lock (_sync)
        {
            FlushedBatches.Add([.. ticks]);
        }
    }

    public void CompleteSession(
        long sessionId,
        DateTimeOffset endedAtUtc,
        IReadOnlyList<SecondTickSnapshot> remainingTicks,
        AttributionReport attribution)
    {
        lock (_sync)
        {
            CompleteCalls++;
            if (remainingTicks.Count > 0)
            {
                FlushedBatches.Add([.. remainingTicks]);
            }

            if (_sessions.TryGetValue(sessionId, out var stored))
            {
                var lastTick = remainingTicks.Count > 0 ? remainingTicks[^1] : null;
                var record = stored.Record with
                {
                    EndedAtUtc = endedAtUtc,
                    Status = SessionStatus.Completed,
                    ActiveSeconds = lastTick?.SecondOffset ?? stored.Record.ActiveSeconds,
                    TotalRxBytes = lastTick?.CumulativeRxBytes ?? stored.Record.TotalRxBytes,
                    TotalTxBytes = lastTick?.CumulativeTxBytes ?? stored.Record.TotalTxBytes,
                };
                var report = stored.Report with
                {
                    Session = record,
                    TopActions = attribution.TopActions,
                    Spikes = attribution.Spikes,
                };
                _sessions[sessionId] = new StoredSession(record, report);
            }
        }
    }

    public void UpdateSessionNote(long sessionId, string note)
    {
        lock (_sync)
        {
            if (_sessions.TryGetValue(sessionId, out var stored))
            {
                var record = stored.Record with { Note = note ?? string.Empty };
                _sessions[sessionId] = new StoredSession(record, stored.Report with { Session = record });
            }
        }
    }

    public void RecordAlerts(long sessionId, IReadOnlyList<SessionAlertRecord> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        if (alerts.Count == 0)
        {
            return;
        }

        lock (_sync)
        {
            RecordedAlerts.AddRange(alerts);
            if (_sessions.TryGetValue(sessionId, out var stored))
            {
                var combined = stored.Report.Alerts.Concat(alerts).ToList();
                _sessions[sessionId] = new StoredSession(stored.Record, stored.Report with { Alerts = combined });
            }
        }
    }

    public SessionReport? GetSessionReport(long sessionId)
    {
        lock (_sync)
        {
            return _sessions.TryGetValue(sessionId, out var stored) ? stored.Report : null;
        }
    }

    public IReadOnlyList<SessionRecord> ListSessions()
    {
        lock (_sync)
        {
            return _sessions.Values
                .Select(s => s.Record)
                .OrderByDescending(r => r.StartedAtUtc)
                .ThenByDescending(r => r.Id)
                .ToList();
        }
    }

    public void DeleteSession(long sessionId)
    {
        lock (_sync)
        {
            _sessions.Remove(sessionId);
        }
    }

    public long DatabaseSizeBytes { get; set; } = 4096;
    public int DeleteAllSessionsCalls { get; private set; }
    public int VacuumCalls { get; private set; }

    public long GetDatabaseSizeBytes() => DatabaseSizeBytes;

    public void DeleteAllSessions()
    {
        lock (_sync)
        {
            DeleteAllSessionsCalls++;
            _sessions.Clear();
            DatabaseSizeBytes = 0;
        }
    }

    public void Vacuum()
    {
        lock (_sync)
        {
            VacuumCalls++;
        }
    }

    public void SeedSession(SessionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        lock (_sync)
        {
            _sessions[report.Session.Id] = new StoredSession(report.Session, report);
            if (report.Session.Id >= _nextId)
            {
                _nextId = report.Session.Id + 1;
            }
        }
    }

    private sealed record StoredSession(SessionRecord Record, SessionReport Report);
}

public sealed class SessionRepositorySpy : ISessionRepository
{
    public List<SessionMetadata> CreateCalls { get; } = [];
    public List<(long SessionId, IReadOnlyList<SecondTickSnapshot> Ticks)> FlushedBatches { get; } = [];
    public List<(long SessionId, DateTimeOffset EndedAtUtc, IReadOnlyList<SecondTickSnapshot> RemainingTicks, AttributionReport Attribution)> CompletedSessions { get; } = [];
    public List<(long SessionId, string Note)> NoteUpdates { get; } = [];
    public List<(long SessionId, IReadOnlyList<SessionAlertRecord> Alerts)> RecordedAlerts { get; } = [];
    public List<long> DeletedSessionIds { get; } = [];

    public void Initialize()
    {
    }

    public IReadOnlyList<SessionRecord> RecoverInterruptedSessions(DateTimeOffset recoveredAtUtc) => [];

    public long CreateSession(SessionMetadata metadata)
    {
        CreateCalls.Add(metadata);
        return CreateCalls.Count;
    }

    public void FlushBatch(long sessionId, IReadOnlyList<SecondTickSnapshot> ticks)
    {
        FlushedBatches.Add((sessionId, [.. ticks]));
    }

    public void CompleteSession(
        long sessionId,
        DateTimeOffset endedAtUtc,
        IReadOnlyList<SecondTickSnapshot> remainingTicks,
        AttributionReport attribution)
    {
        CompletedSessions.Add((sessionId, endedAtUtc, [.. remainingTicks], attribution));
    }

    public void UpdateSessionNote(long sessionId, string note)
    {
        NoteUpdates.Add((sessionId, note));
    }

    public void RecordAlerts(long sessionId, IReadOnlyList<SessionAlertRecord> alerts)
    {
        RecordedAlerts.Add((sessionId, [.. alerts]));
    }

    public SessionReport? GetSessionReport(long sessionId) => null;

    public IReadOnlyList<SessionRecord> ListSessions() => [];

    public void DeleteSession(long sessionId)
    {
        DeletedSessionIds.Add(sessionId);
    }

    public long DatabaseSizeBytes { get; set; } = 8192;
    public int DeleteAllSessionsCalls { get; private set; }
    public int VacuumCalls { get; private set; }

    public long GetDatabaseSizeBytes() => DatabaseSizeBytes;

    public void DeleteAllSessions()
    {
        DeleteAllSessionsCalls++;
    }

    public void Vacuum()
    {
        VacuumCalls++;
    }
}

public sealed class InMemorySettingsStore : ISettingsStore
{
    public string SettingsPath { get; set; } = "C:\\Fake\\settings.json";
    public bool LastLoadRecoveredFromCorruption { get; set; }
    public AppSettings StoredSettings { get; set; } = AppSettings.Default;
    public int SaveCalls { get; private set; }
    public AppSettings? LastSavedSettings { get; private set; }

    public AppSettings Load() => StoredSettings;

    public void Save(AppSettings settings)
    {
        SaveCalls++;
        LastSavedSettings = settings;
        StoredSettings = settings;
    }
}

public sealed class StubConfirmationDialogService : IConfirmationDialogService
{
    public bool ResultToReturn { get; set; } = true;
    public List<(string Title, string Message)> Prompts { get; } = [];

    public bool Confirm(string title, string message)
    {
        Prompts.Add((title, message));
        return ResultToReturn;
    }
}

public sealed class ReportExportServiceSpy : IReportExportService
{
    public List<string> ClipboardTexts { get; } = [];
    public List<(string DefaultFileName, string Filter)> SavePrompts { get; } = [];
    public List<(string Path, string Content)> WrittenFiles { get; } = [];
    public string? SavePathToReturn { get; set; }

    public void CopyTextToClipboard(string text) => ClipboardTexts.Add(text);

    public string? PromptSaveFile(string defaultFileName, string filter)
    {
        SavePrompts.Add((defaultFileName, filter));
        return SavePathToReturn;
    }

    public void WriteAllText(string path, string content) => WrittenFiles.Add((path, content));
}
