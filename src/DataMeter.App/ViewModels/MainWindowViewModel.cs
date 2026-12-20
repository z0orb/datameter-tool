using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ISessionRepository? _sessionRepository;
    private readonly IClock? _clock;
    private long? _recoveredSessionId;

    public MainWindowViewModel(
        LiveSessionViewModel liveSession,
        SessionReportViewModel? sessionReport = null,
        ISessionRepository? sessionRepository = null,
        IClock? clock = null,
        HistoryViewModel? history = null,
        CompareViewModel? compare = null,
        SettingsViewModel? settings = null)
    {
        ArgumentNullException.ThrowIfNull(liveSession);
        LiveSession = liveSession;
        SessionReport = sessionReport;
        History = history;
        Compare = compare;
        Settings = settings;
        _sessionRepository = sessionRepository;
        _clock = clock;

        LiveSession.PropertyChanged += OnLiveSessionPropertyChanged;
        LiveSession.SessionReportReady += OnSessionReportReady;

        if (SessionReport is not null)
        {
            SessionReport.BackToLiveRequested += OnBackToLiveRequested;
        }

        if (History is not null)
        {
            History.OpenReportRequested += OnHistoryOpenReportRequested;
            History.CompareSessionRequested += OnHistoryCompareRequested;
            History.HistoryChanged += OnHistoryChanged;
        }
    }

    public LiveSessionViewModel LiveSession { get; }
    public SessionReportViewModel? SessionReport { get; }
    public HistoryViewModel? History { get; }
    public CompareViewModel? Compare { get; }
    public SettingsViewModel? Settings { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SectionTitle))]
    [NotifyPropertyChangedFor(nameof(SectionDescription))]
    [NotifyPropertyChangedFor(nameof(IsLiveSelected))]
    [NotifyPropertyChangedFor(nameof(IsReportSelected))]
    [NotifyPropertyChangedFor(nameof(IsHistorySelected))]
    [NotifyPropertyChangedFor(nameof(IsCompareSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingsSelected))]
    [NotifyPropertyChangedFor(nameof(IsPlaceholderSelected))]
    private NavigationSection _selectedSection = NavigationSection.Live;

    [ObservableProperty]
    private bool _hasRecoveredBanner;

    [ObservableProperty]
    private string _recoveredBannerText = string.Empty;

    public string StatusBarText
    {
        get
        {
            var state = LiveSession.SessionState switch
            {
                SessionState.Running => "Logging",
                SessionState.Paused => "Paused",
                _ => "Ready",
            };

            var mode = LiveSession.IsGamingModeActive ? " · Gaming Mode" : string.Empty;
            var alerts = LiveSession.AlertCount > 0 ? $" · Alerts: {LiveSession.AlertCount}" : string.Empty;
            return $"DataMeter · {state}{mode}{alerts} · Read-Only ETW Monitor";
        }
    }

    public string SectionTitle => SelectedSection switch
    {
        NavigationSection.Live => "Live Session",
        NavigationSection.Report => "Session Report",
        NavigationSection.History => "Session History",
        NavigationSection.Compare => "Compare Sessions",
        NavigationSection.Settings => "Settings",
        _ => "Live Session",
    };

    public string SectionDescription => SelectedSection switch
    {
        NavigationSection.Live => "Start a logging session to monitor real-time per-application upload and download usage over your selected adapter.",
        NavigationSection.Report => "Inspect totals, top draining actions, timeline spikes, and per-app domain details for a completed session.",
        NavigationSection.History => "Browse completed and recovered logging sessions, inspect reports, and manage session notes.",
        NavigationSection.Compare => "Compare two saved sessions side by side, including total MB and normalized MB/hour rates.",
        NavigationSection.Settings => "Configure adapter defaults, data units, watchdog alert thresholds, privacy options, and tray behavior.",
        _ => string.Empty,
    };

    public bool IsLiveSelected => SelectedSection == NavigationSection.Live;
    public bool IsReportSelected => SelectedSection == NavigationSection.Report;
    public bool IsHistorySelected => SelectedSection == NavigationSection.History;
    public bool IsCompareSelected => SelectedSection == NavigationSection.Compare;
    public bool IsSettingsSelected => SelectedSection == NavigationSection.Settings;
    public bool IsPlaceholderSelected =>
        (IsHistorySelected && History is null)
        || (IsCompareSelected && Compare is null)
        || (IsSettingsSelected && Settings is null);

    public void InitializeStartupRecovery()
    {
        if (_sessionRepository is null || _clock is null)
        {
            return;
        }

        try
        {
            var recovered = _sessionRepository.RecoverInterruptedSessions(_clock.UtcNow);
            if (recovered.Count == 0)
            {
                return;
            }

            _recoveredSessionId = recovered[^1].Id;
            RecoveredBannerText = recovered.Count == 1
                ? $"Recovered 1 interrupted session from {recovered[^1].StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}."
                : $"Recovered {recovered.Count} interrupted sessions. Latest started {recovered[^1].StartedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}.";
            HasRecoveredBanner = true;
        }
        catch
        {
            // Startup recovery should never prevent launching the app.
        }
    }

    public void OpenReport(SessionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (SessionReport is null)
        {
            return;
        }

        SessionReport.LoadReport(report);
        SelectedSection = NavigationSection.Report;
    }

    public void Dispose()
    {
        LiveSession.PropertyChanged -= OnLiveSessionPropertyChanged;
        LiveSession.SessionReportReady -= OnSessionReportReady;
        if (SessionReport is not null)
        {
            SessionReport.BackToLiveRequested -= OnBackToLiveRequested;
        }

        if (History is not null)
        {
            History.OpenReportRequested -= OnHistoryOpenReportRequested;
            History.CompareSessionRequested -= OnHistoryCompareRequested;
            History.HistoryChanged -= OnHistoryChanged;
        }
    }

    [RelayCommand]
    private void Navigate(NavigationSection section)
    {
        SelectedSection = section;
        switch (section)
        {
            case NavigationSection.History:
                History?.Refresh();
                break;
            case NavigationSection.Compare:
                Compare?.Refresh();
                break;
            case NavigationSection.Settings:
                Settings?.RefreshStorageInfo();
                break;
        }
    }

    [RelayCommand]
    private void OpenRecoveredReport()
    {
        if (_sessionRepository is null || !_recoveredSessionId.HasValue)
        {
            return;
        }

        var report = _sessionRepository.GetSessionReport(_recoveredSessionId.Value);
        HasRecoveredBanner = false;
        if (report is not null)
        {
            OpenReport(report);
        }
    }

    [RelayCommand]
    private void DismissRecoveredBanner()
    {
        HasRecoveredBanner = false;
    }

    private void OnSessionReportReady(SessionReport report)
    {
        OpenReport(report);
    }

    private void OnBackToLiveRequested()
    {
        SelectedSection = NavigationSection.Live;
    }

    private void OnHistoryOpenReportRequested(SessionReport report)
    {
        OpenReport(report);
    }

    private void OnHistoryCompareRequested(long sessionId)
    {
        Compare?.SelectSessionForComparison(sessionId);
        SelectedSection = NavigationSection.Compare;
    }

    private void OnHistoryChanged()
    {
        Compare?.Refresh();
    }

    private void OnLiveSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LiveSessionViewModel.SessionState)
            or nameof(LiveSessionViewModel.IsGamingModeActive)
            or nameof(LiveSessionViewModel.AlertCount))
        {
            OnPropertyChanged(nameof(StatusBarText));
        }
    }
}
