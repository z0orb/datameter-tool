using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.App.Services;
using DataMeter.App.Tray;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Engine;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;
using DataMeter.Core.Watchdog;

namespace DataMeter.App.ViewModels;

public sealed partial class LiveSessionViewModel : ObservableObject, IDisposable
{
    private const string WifiSettingsUri = "ms-settings:network-wifi";
    private const string EthernetSettingsUri = "ms-settings:network-ethernet";

    private readonly SessionController _sessionController;
    private readonly TrafficFilter _trafficFilter;
    private readonly IAdapterMonitor _adapterMonitor;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly ISystemSettingsLauncher _settingsLauncher;
    private readonly IAppIconProvider _iconProvider;
    private readonly IClock _clock;
    private readonly SessionStorageWriter _storageWriter;
    private readonly WatchdogEvaluator _watchdogEvaluator;
    private readonly AlertNotifier? _alertNotifier;
    private readonly GamingModeController? _gamingModeController;
    private readonly ITrayService? _trayService;
    private readonly Dictionary<string, LiveAppRowViewModel> _allRowsByKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<TimelinePoint> _timelineHistory = [];
    private readonly object _backgroundLock = new();
    private readonly List<TimelinePoint> _bufferedTimelinePoints = [];
    private readonly List<AlertEvent> _sessionAlerts = [];

    private SecondTickSnapshot? _latestSnapshot;
    private bool _hasUnreadAlert;
    private int _suppressedUiTickCount;
    private bool _updatingAdapters;
    private bool _disposed;
    private ByteUnitMode _unitMode = ByteUnitMode.Decimal;
    private bool _excludePrivateLan = true;

    public LiveSessionViewModel(
        SessionController sessionController,
        TrafficFilter trafficFilter,
        IAdapterMonitor adapterMonitor,
        IUiDispatcher uiDispatcher,
        ISystemSettingsLauncher settingsLauncher,
        IAppIconProvider iconProvider,
        ISessionRepository? sessionRepository = null,
        ActionClassifier? actionClassifier = null,
        IClock? clock = null,
        WatchdogEvaluator? watchdogEvaluator = null,
        AlertNotifier? alertNotifier = null,
        GamingModeController? gamingModeController = null,
        ITrayService? trayService = null)
    {
        ArgumentNullException.ThrowIfNull(sessionController);
        ArgumentNullException.ThrowIfNull(trafficFilter);
        ArgumentNullException.ThrowIfNull(adapterMonitor);
        ArgumentNullException.ThrowIfNull(uiDispatcher);
        ArgumentNullException.ThrowIfNull(settingsLauncher);
        ArgumentNullException.ThrowIfNull(iconProvider);

        _sessionController = sessionController;
        _trafficFilter = trafficFilter;
        _adapterMonitor = adapterMonitor;
        _uiDispatcher = uiDispatcher;
        _settingsLauncher = settingsLauncher;
        _iconProvider = iconProvider;
        _clock = clock ?? new SystemClock();
        _storageWriter = new SessionStorageWriter(sessionRepository, actionClassifier);
        _watchdogEvaluator = watchdogEvaluator ?? new WatchdogEvaluator();
        _alertNotifier = alertNotifier;
        _gamingModeController = gamingModeController;
        _trayService = trayService;
        _audioChimeEnabled = _alertNotifier?.AudioChimeEnabled ?? true;

        SortModes =
        [
            LiveAppSortMode.TotalBytes,
            LiveAppSortMode.LiveRate,
            LiveAppSortMode.DownloadBytes,
            LiveAppSortMode.UploadBytes,
            LiveAppSortMode.Name,
        ];

        _sessionState = _sessionController.State;

        var initialAdapters = _adapterMonitor.CurrentAdapters;
        _trafficFilter.UpdateAdapters(initialAdapters);
        RebuildAdapterOptions(initialAdapters);
        UpdateMeteredStatus(initialAdapters);
        ApplyFilterOptions();

        _adapterMonitor.AdaptersChanged += OnAdaptersChanged;
        _sessionController.TickEmitted += OnTickEmitted;
        _sessionController.StateChanged += OnStateChanged;

        if (_gamingModeController is not null)
        {
            _gamingModeController.EnteredGamingMode += OnEnteredGamingMode;
            _gamingModeController.ExitedGamingMode += OnExitedGamingMode;
        }
    }

    public ObservableCollection<AdapterOptionViewModel> AdapterOptions { get; } = [];
    public ObservableCollection<LiveAppRowViewModel> Apps { get; } = [];
    public ObservableCollection<AlertLogItemViewModel> Alerts { get; } = [];
    public IReadOnlyList<LiveAppSortMode> SortModes { get; }
    public IReadOnlyList<TimelinePoint> TimelineHistory => _timelineHistory;
    public int SuppressedUiTickCount => Volatile.Read(ref _suppressedUiTickCount);

    public event Action<TimelinePoint>? TimelinePointAdded;
    public event Action<IReadOnlyList<TimelinePoint>>? TimelineHydrateRequested;
    public event Action? TimelineResetRequested;
    public event Action<SessionReport>? SessionReportReady;
    public event Action? MinimizeToTrayRequested;

    [ObservableProperty]
    private AdapterOptionViewModel? _selectedAdapter;

    [ObservableProperty]
    private MeteredStatus _meteredStatus = MeteredStatus.Unknown;

    [ObservableProperty]
    private string _meteredBadgeText = "Metered: Unknown";

    [ObservableProperty]
    private string _meteredSettingsUri = EthernetSettingsUri;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionStateLabel))]
    [NotifyPropertyChangedFor(nameof(CanStart))]
    [NotifyPropertyChangedFor(nameof(CanPause))]
    [NotifyPropertyChangedFor(nameof(CanResume))]
    [NotifyPropertyChangedFor(nameof(CanStop))]
    [NotifyCanExecuteChangedFor(nameof(StartSessionCommand))]
    [NotifyCanExecuteChangedFor(nameof(PauseSessionCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResumeSessionCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopSessionCommand))]
    private SessionState _sessionState;

    public string SessionStateLabel => SessionState switch
    {
        SessionState.Running => "Logging",
        SessionState.Paused => "Paused",
        SessionState.Stopped => "Stopped",
        _ => "Ready",
    };

    public bool CanStart => SessionState is SessionState.Idle or SessionState.Stopped;
    public bool CanPause => SessionState == SessionState.Running;
    public bool CanResume => SessionState == SessionState.Paused;
    public bool CanStop => SessionState is SessionState.Running or SessionState.Paused;

    [ObservableProperty]
    private string _elapsedText = "00:00";

    [ObservableProperty]
    private string _liveDownRateText = "0 B/s";

    [ObservableProperty]
    private string _liveUpRateText = "0 B/s";

    [ObservableProperty]
    private string _totalBytesText = "0 B";

    [ObservableProperty]
    private string _totalBreakdownText = "↓ 0 B · ↑ 0 B";

    [ObservableProperty]
    private int _activeAppCount;

    [ObservableProperty]
    private long _droppedEventCount;

    [ObservableProperty]
    private bool _hasDroppedEvents;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private LiveAppSortMode _selectedSortMode = LiveAppSortMode.TotalBytes;

    [ObservableProperty]
    private bool _isFullSessionChart;

    [ObservableProperty]
    private bool _hasError;

    [ObservableProperty]
    private string _errorBannerTitle = string.Empty;

    [ObservableProperty]
    private string _errorBannerMessage = string.Empty;

    [ObservableProperty]
    private int _alertCount;

    [ObservableProperty]
    private bool _hasAlerts;

    [ObservableProperty]
    private bool _hasActiveAlertBanner;

    [ObservableProperty]
    private string _latestAlertTitle = string.Empty;

    [ObservableProperty]
    private string _latestAlertMessage = string.Empty;

    [ObservableProperty]
    private bool _isAlertLogExpanded;

    [ObservableProperty]
    private bool _isGamingModeActive;

    [ObservableProperty]
    private bool _audioChimeEnabled = true;

    partial void OnAudioChimeEnabledChanged(bool value)
    {
        if (_alertNotifier is not null)
        {
            _alertNotifier.AudioChimeEnabled = value;
        }
    }

    partial void OnSelectedAdapterChanged(AdapterOptionViewModel? value)
    {
        if (_updatingAdapters)
        {
            return;
        }

        ApplyFilterOptions();
        UpdateMeteredStatus(_adapterMonitor.CurrentAdapters);
    }

    partial void OnSearchTextChanged(string value)
    {
        SyncVisibleRows();
    }

    partial void OnSelectedSortModeChanged(LiveAppSortMode value)
    {
        SyncVisibleRows();
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void StartSession()
    {
        ClearError();
        ResetLiveDisplay();
        _watchdogEvaluator.Reset();
        _trayService?.ClearAlertIndicator();
        ApplyFilterOptions();

        try
        {
            _storageWriter.BeginSession(BuildSessionMetadata());
            _sessionController.Start();
        }
        catch (UnauthorizedAccessException ex)
        {
            _storageWriter.AbortSession();
            SetError(
                "Administrator Elevation Required",
                $"Unable to start the ETW capture session ({ex.Message}). Relaunch DataMeter as Administrator via the UAC prompt.");
        }
        catch (Exception ex)
        {
            _storageWriter.AbortSession();
            SetError(
                "Unable to Start ETW Capture",
                $"ETW session initialization failed: {ex.Message}. Check if another trace session hit the system limit, then try again.");
        }
    }

    [RelayCommand(CanExecute = nameof(CanPause))]
    private void PauseSession()
    {
        _sessionController.Pause();
    }

    [RelayCommand(CanExecute = nameof(CanResume))]
    private void ResumeSession()
    {
        _sessionController.Resume();
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void StopSession()
    {
        _sessionController.Stop();
        var report = _storageWriter.CompleteSession(_clock.UtcNow, BuildSessionMetadata());
        SessionReportReady?.Invoke(report);
    }

    [RelayCommand]
    private void OpenMeteredSettings()
    {
        _settingsLauncher.OpenUri(MeteredSettingsUri);
    }

    [RelayCommand]
    private void RefreshAdapters()
    {
        _adapterMonitor.Refresh();
    }

    [RelayCommand]
    private void DismissError()
    {
        ClearError();
    }

    [RelayCommand]
    private void SetChartWindow(bool fullSession)
    {
        IsFullSessionChart = fullSession;
    }

    [RelayCommand]
    private void DismissAlertBanner()
    {
        HasActiveAlertBanner = false;
        _hasUnreadAlert = false;
        _trayService?.ClearAlertIndicator();
    }

    [RelayCommand]
    private void ToggleAlertLog()
    {
        IsAlertLogExpanded = !IsAlertLogExpanded;
    }

    [RelayCommand]
    private void MinimizeToTray()
    {
        MinimizeToTrayRequested?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _adapterMonitor.AdaptersChanged -= OnAdaptersChanged;
        _sessionController.TickEmitted -= OnTickEmitted;
        _sessionController.StateChanged -= OnStateChanged;
        if (_gamingModeController is not null)
        {
            _gamingModeController.EnteredGamingMode -= OnEnteredGamingMode;
            _gamingModeController.ExitedGamingMode -= OnExitedGamingMode;
        }

        _storageWriter.Dispose();
    }

    private void OnAdaptersChanged(IReadOnlyList<AdapterInfo> adapters)
    {
        _trafficFilter.UpdateAdapters(adapters);

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            RebuildAdapterOptions(adapters);
            UpdateMeteredStatus(adapters);
            ApplyFilterOptions();
        });
    }

    private void OnStateChanged(SessionState state)
    {
        long rx;
        long tx;
        long total;
        lock (_backgroundLock)
        {
            rx = _latestSnapshot?.TickRxBytes ?? 0;
            tx = _latestSnapshot?.TickTxBytes ?? 0;
            total = _latestSnapshot is not null
                ? _latestSnapshot.CumulativeRxBytes + _latestSnapshot.CumulativeTxBytes
                : 0;
        }

        _trayService?.UpdateState(state, _hasUnreadAlert, rx, tx, total);

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            SessionState = state;
        });
    }

    private void OnTickEmitted(SecondTickSnapshot snapshot)
    {
        _storageWriter.RecordTick(snapshot);

        var newAlerts = _watchdogEvaluator.Evaluate(snapshot);
        if (newAlerts.Count > 0)
        {
            foreach (var alert in newAlerts)
            {
                _storageWriter.RecordAlert(alert);
                _alertNotifier?.Notify(alert);
            }

            lock (_backgroundLock)
            {
                _sessionAlerts.AddRange(newAlerts);
                _hasUnreadAlert = true;
            }
        }

        var point = new TimelinePoint(
            snapshot.SecondOffset,
            snapshot.TickRxBytes / 1000.0,
            snapshot.TickTxBytes / 1000.0);

        lock (_backgroundLock)
        {
            _latestSnapshot = snapshot;
            _bufferedTimelinePoints.Add(point);
        }

        _trayService?.UpdateState(
            snapshot.State,
            _hasUnreadAlert,
            snapshot.TickRxBytes,
            snapshot.TickTxBytes,
            snapshot.CumulativeRxBytes + snapshot.CumulativeTxBytes);

        // Gaming Mode suspends all UI dispatcher calls, collection updates, and chart redraws.
        if (_gamingModeController?.IsGamingModeActive == true)
        {
            Interlocked.Increment(ref _suppressedUiTickCount);
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            ApplySnapshot(snapshot, point);
            SyncAlertLogUi();
        });
    }

    private void OnEnteredGamingMode()
    {
        IsGamingModeActive = true;
    }

    private void OnExitedGamingMode()
    {
        _hasUnreadAlert = false;
        _trayService?.ClearAlertIndicator();

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed)
            {
                return;
            }

            IsGamingModeActive = false;
            HydrateFromBackgroundState();
        });
    }

    private void HydrateFromBackgroundState()
    {
        SecondTickSnapshot? latest;
        List<TimelinePoint> bufferedPoints;

        lock (_backgroundLock)
        {
            latest = _latestSnapshot;
            bufferedPoints = [.. _bufferedTimelinePoints];
        }

        if (latest is not null)
        {
            ApplySnapshotData(latest);
        }

        _timelineHistory.Clear();
        _timelineHistory.AddRange(bufferedPoints);
        TimelineHydrateRequested?.Invoke(_timelineHistory);
        SyncAlertLogUi();
    }

    private void ApplySnapshot(SecondTickSnapshot snapshot, TimelinePoint point)
    {
        ApplySnapshotData(snapshot);
        _timelineHistory.Add(point);
        TimelinePointAdded?.Invoke(point);
    }

    public ByteUnitMode UnitMode
    {
        get => _unitMode;
        set
        {
            if (_unitMode == value)
            {
                return;
            }

            _unitMode = value;
            if (_latestSnapshot is not null)
            {
                ApplySnapshotData(_latestSnapshot);
            }
        }
    }

    public bool ExcludePrivateLan
    {
        get => _excludePrivateLan;
        set
        {
            if (_excludePrivateLan == value)
            {
                return;
            }

            _excludePrivateLan = value;
            ApplyFilterOptions();
        }
    }

    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var sanitized = settings.Sanitize();

        _unitMode = sanitized.UnitMode;
        _excludePrivateLan = sanitized.ExcludePrivateLan;
        AudioChimeEnabled = sanitized.EnableAudioChime;

        if (SessionState is SessionState.Idle or SessionState.Stopped)
        {
            AdapterOptionViewModel? target = null;
            if (sanitized.DefaultAdapterMode == AdapterSelectionMode.SpecificAdapter && !string.IsNullOrEmpty(sanitized.DefaultAdapterId))
            {
                target = AdapterOptions.FirstOrDefault(
                    opt => opt.Mode == AdapterSelectionMode.SpecificAdapter
                        && string.Equals(opt.AdapterId, sanitized.DefaultAdapterId, StringComparison.OrdinalIgnoreCase));
            }

            SelectedAdapter = target ?? AdapterOptionViewModel.AllInternet;
        }

        ApplyFilterOptions();
        if (_latestSnapshot is not null)
        {
            ApplySnapshotData(_latestSnapshot);
        }
    }

    private void ApplySnapshotData(SecondTickSnapshot snapshot)
    {
        var unitMode = _unitMode;

        ElapsedText = DurationFormatter.FormatElapsed(snapshot.SecondOffset);
        LiveDownRateText = ByteFormatter.FormatRate(snapshot.TickRxBytes, unitMode);
        LiveUpRateText = ByteFormatter.FormatRate(snapshot.TickTxBytes, unitMode);

        var totalBytes = snapshot.CumulativeRxBytes + snapshot.CumulativeTxBytes;
        TotalBytesText = ByteFormatter.FormatBytes(totalBytes, unitMode);
        TotalBreakdownText = $"↓ {ByteFormatter.FormatBytes(snapshot.CumulativeRxBytes, unitMode)} · ↑ {ByteFormatter.FormatBytes(snapshot.CumulativeTxBytes, unitMode)}";

        DroppedEventCount = snapshot.DroppedEventCount;
        HasDroppedEvents = snapshot.DroppedEventCount > 0;

        // Update existing row instances in place to preserve selection, scroll position, and expansion.
        foreach (var summary in snapshot.Apps)
        {
            if (_allRowsByKey.TryGetValue(summary.AppKey, out var existing))
            {
                existing.Update(summary, totalBytes, unitMode);
            }
            else
            {
                var icon = _iconProvider.GetIcon(summary.ExecutablePath);
                var row = new LiveAppRowViewModel(summary, icon, totalBytes, unitMode);
                _allRowsByKey[summary.AppKey] = row;
            }
        }

        ActiveAppCount = _allRowsByKey.Count;
        SyncVisibleRows();
    }

    private void SyncAlertLogUi()
    {
        List<AlertEvent> snapshotAlerts;
        lock (_backgroundLock)
        {
            if (_sessionAlerts.Count == Alerts.Count)
            {
                return;
            }

            snapshotAlerts = [.. _sessionAlerts];
        }

        for (var i = Alerts.Count; i < snapshotAlerts.Count; i++)
        {
            Alerts.Insert(0, new AlertLogItemViewModel(snapshotAlerts[i]));
        }

        AlertCount = snapshotAlerts.Count;
        HasAlerts = snapshotAlerts.Count > 0;
        if (snapshotAlerts.Count > 0)
        {
            var latest = snapshotAlerts[^1];
            LatestAlertTitle = latest.Title;
            LatestAlertMessage = latest.Message;
            HasActiveAlertBanner = true;
        }
    }

    private void SyncVisibleRows()
    {
        var query = SearchText.Trim();
        var hasQuery = query.Length > 0;

        var filtered = new List<LiveAppRowViewModel>(_allRowsByKey.Count);
        foreach (var row in _allRowsByKey.Values)
        {
            if (!hasQuery
                || row.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || row.AppKey.Contains(query, StringComparison.OrdinalIgnoreCase)
                || row.ServiceNamesSummary.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                filtered.Add(row);
            }
        }

        filtered.Sort(CompareRows);

        var keepSet = new HashSet<LiveAppRowViewModel>(filtered);
        for (var i = Apps.Count - 1; i >= 0; i--)
        {
            if (!keepSet.Contains(Apps[i]))
            {
                Apps.RemoveAt(i);
            }
        }

        for (var targetIndex = 0; targetIndex < filtered.Count; targetIndex++)
        {
            var item = filtered[targetIndex];
            var currentIndex = Apps.IndexOf(item);
            if (currentIndex < 0)
            {
                Apps.Insert(targetIndex, item);
            }
            else if (currentIndex != targetIndex)
            {
                Apps.Move(currentIndex, targetIndex);
            }
        }
    }

    private int CompareRows(LiveAppRowViewModel a, LiveAppRowViewModel b)
    {
        var cmp = SelectedSortMode switch
        {
            LiveAppSortMode.LiveRate => b.RateTotalBps.CompareTo(a.RateTotalBps),
            LiveAppSortMode.DownloadBytes => b.RxBytes.CompareTo(a.RxBytes),
            LiveAppSortMode.UploadBytes => b.TxBytes.CompareTo(a.TxBytes),
            LiveAppSortMode.Name => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
            _ => b.TotalBytes.CompareTo(a.TotalBytes),
        };

        return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
    }

    private void RebuildAdapterOptions(IReadOnlyList<AdapterInfo> adapters)
    {
        var previousMode = SelectedAdapter?.Mode ?? AdapterSelectionMode.AllInternetAdapters;
        var previousId = SelectedAdapter?.AdapterId;

        _updatingAdapters = true;
        try
        {
            AdapterOptions.Clear();
            AdapterOptions.Add(AdapterOptionViewModel.AllInternet);

            var physical = new List<AdapterInfo>();
            var virtualAdapters = new List<AdapterInfo>();

            foreach (var adapter in adapters)
            {
                if (adapter.Kind == AdapterKind.Loopback)
                {
                    continue;
                }

                if (adapter.IsPhysicalInternet)
                {
                    physical.Add(adapter);
                }
                else
                {
                    virtualAdapters.Add(adapter);
                }
            }

            foreach (var adapter in physical)
            {
                AdapterOptions.Add(AdapterOptionViewModel.FromAdapter(adapter));
            }

            foreach (var adapter in virtualAdapters)
            {
                AdapterOptions.Add(AdapterOptionViewModel.FromAdapter(adapter));
            }

            AdapterOptionViewModel? match = null;
            if (previousMode == AdapterSelectionMode.SpecificAdapter && !string.IsNullOrEmpty(previousId))
            {
                match = AdapterOptions.FirstOrDefault(
                    opt => opt.Mode == AdapterSelectionMode.SpecificAdapter
                        && string.Equals(opt.AdapterId, previousId, StringComparison.OrdinalIgnoreCase));
            }

            SelectedAdapter = match ?? AdapterOptionViewModel.AllInternet;
        }
        finally
        {
            _updatingAdapters = false;
        }
    }

    private void UpdateMeteredStatus(IReadOnlyList<AdapterInfo> adapters)
    {
        var selected = SelectedAdapter;
        MeteredStatus status;
        string uri;

        if (selected is { Mode: AdapterSelectionMode.SpecificAdapter, Adapter: not null })
        {
            status = selected.Adapter.MeteredStatus;
            uri = selected.Adapter.Kind == AdapterKind.Wifi ? WifiSettingsUri : EthernetSettingsUri;
        }
        else
        {
            var activePhysical = adapters
                .Where(static a => a.IsUp && a.IsPhysicalInternet)
                .ToList();

            if (activePhysical.Any(static a => a.MeteredStatus == MeteredStatus.Unmetered))
            {
                status = MeteredStatus.Unmetered;
            }
            else if (activePhysical.Any(static a => a.MeteredStatus == MeteredStatus.Metered))
            {
                status = MeteredStatus.Metered;
            }
            else
            {
                status = MeteredStatus.Unknown;
            }

            uri = activePhysical.Any(static a => a.Kind == AdapterKind.Wifi)
                ? WifiSettingsUri
                : EthernetSettingsUri;
        }

        MeteredStatus = status;
        MeteredBadgeText = status switch
        {
            MeteredStatus.Metered => "Metered",
            MeteredStatus.Unmetered => "Unmetered — Windows Update may run",
            _ => "Metered: Unknown",
        };
        MeteredSettingsUri = uri;
    }

    private void ApplyFilterOptions()
    {
        var selected = SelectedAdapter ?? AdapterOptionViewModel.AllInternet;
        _trafficFilter.UpdateOptions(new TrafficFilterOptions(
            selected.Mode,
            selected.AdapterId,
            _excludePrivateLan));
    }

    private void ResetLiveDisplay()
    {
        _allRowsByKey.Clear();
        Apps.Clear();
        Alerts.Clear();
        _timelineHistory.Clear();
        lock (_backgroundLock)
        {
            _bufferedTimelinePoints.Clear();
            _sessionAlerts.Clear();
            _latestSnapshot = null;
            _hasUnreadAlert = false;
        }

        Interlocked.Exchange(ref _suppressedUiTickCount, 0);
        AlertCount = 0;
        HasAlerts = false;
        HasActiveAlertBanner = false;
        LatestAlertTitle = string.Empty;
        LatestAlertMessage = string.Empty;
        IsAlertLogExpanded = false;
        ElapsedText = "00:00";
        LiveDownRateText = "0 B/s";
        LiveUpRateText = "0 B/s";
        TotalBytesText = "0 B";
        TotalBreakdownText = "↓ 0 B · ↑ 0 B";
        ActiveAppCount = 0;
        DroppedEventCount = 0;
        HasDroppedEvents = false;
        TimelineResetRequested?.Invoke();
    }

    private void SetError(string title, string message)
    {
        ErrorBannerTitle = title;
        ErrorBannerMessage = message;
        HasError = true;
    }

    private void ClearError()
    {
        HasError = false;
        ErrorBannerTitle = string.Empty;
        ErrorBannerMessage = string.Empty;
    }

    private SessionMetadata BuildSessionMetadata()
    {
        var selected = SelectedAdapter ?? AdapterOptionViewModel.AllInternet;
        var adapterKind = selected.Adapter?.Kind ?? AdapterKind.Other;
        var adapterName = selected.DisplayLabel;
        var wasMetered = MeteredStatus == MeteredStatus.Metered;

        return new SessionMetadata(
            _clock.UtcNow,
            selected.Mode,
            selected.AdapterId,
            adapterName,
            adapterKind,
            wasMetered);
    }
}
