using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.App.Services;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public enum ReportAppSortMode
{
    TotalBytes,
    DownloadBytes,
    UploadBytes,
    PeakRate,
    Name,
}

public sealed partial class ReportActionCardViewModel : ObservableObject
{
    public ReportActionCardViewModel(int rank, ActionSegment segment, long sessionTotalBytes, ByteUnitMode unitMode)
    {
        Rank = rank;
        Segment = segment;
        StartSecond = segment.StartSecond;
        EndSecond = segment.EndSecond;
        DisplayName = segment.DisplayName;
        CategoryLabel = FormatCategory(segment.Category);
        SummaryLabel = segment.SummaryLabel;
        ContextText = string.IsNullOrWhiteSpace(segment.WindowContext) ? string.Empty : segment.WindowContext;
        DomainsText = segment.TopDomains.Count > 0
            ? string.Join(" · ", segment.TopDomains.Take(3).Select(static d => d.DisplayLabel))
            : string.Empty;
        TimeRangeText = $"{DurationFormatter.FormatElapsed(segment.StartSecond)}–{DurationFormatter.FormatElapsed(segment.EndSecond)}";
        DurationText = DurationFormatter.FormatElapsed(segment.DurationSeconds);
        TotalBytesText = ByteFormatter.FormatBytes(segment.TotalBytes, unitMode);
        SharePercentText = sessionTotalBytes > 0
            ? $"{segment.TotalBytes * 100.0 / sessionTotalBytes:0.0}%"
            : "0.0%";
        ConfidenceLabel = segment.Confidence.ToString();
    }

    public int Rank { get; }
    public string RankLabel => $"#{Rank}";
    public ActionSegment Segment { get; }
    public int StartSecond { get; }
    public int EndSecond { get; }
    public string DisplayName { get; }
    public string CategoryLabel { get; }
    public string SummaryLabel { get; }
    public string ContextText { get; }
    public string DomainsText { get; }
    public string TimeRangeText { get; }
    public string DurationText { get; }
    public string TotalBytesText { get; }
    public string SharePercentText { get; }
    public string ConfidenceLabel { get; }

    [ObservableProperty]
    private bool _isSelected;

    public static string FormatCategory(ActionCategory category) => category switch
    {
        ActionCategory.VoiceCallUdp => "Voice Call (UDP)",
        ActionCategory.LiveStreamVideoUdp => "Live Stream / Video (UDP)",
        ActionCategory.OnlineGaming => "Online Gaming",
        ActionCategory.ForegroundBrowsingMedia => "Browsing / Media",
        ActionCategory.ForegroundVideoStreaming => "Video Streaming",
        ActionCategory.BackgroundBulkDownload => "Background Download",
        ActionCategory.BackgroundUpload => "Background Upload",
        ActionCategory.BackgroundIdleTelemetry => "Background Idle",
        ActionCategory.ForegroundGeneral => "Foreground Activity",
        _ => category.ToString(),
    };
}

public sealed class ReportSpikeChipViewModel(SpikeEvent spike, ByteUnitMode unitMode)
{
    public SpikeEvent Spike { get; } = spike;
    public int StartSecond => Spike.StartSecond;
    public int EndSecond => Spike.EndSecond;
    public string Label =>
        $"{DurationFormatter.FormatElapsed(Spike.StartSecond)}–{DurationFormatter.FormatElapsed(Spike.EndSecond)} · {ByteFormatter.FormatBytes(Spike.TotalBytes, unitMode)} · {Spike.PrimaryAppName}";
}

public sealed class ReportDomainRowViewModel(DomainTrafficSummary domain, long appTotalBytes, ByteUnitMode unitMode)
{
    public string DisplayLabel { get; } = domain.DisplayLabel;
    public string Domain { get; } = domain.Domain;
    public string DownText { get; } = ByteFormatter.FormatBytes(domain.RxBytes, unitMode);
    public string UpText { get; } = ByteFormatter.FormatBytes(domain.TxBytes, unitMode);
    public string TotalText { get; } = ByteFormatter.FormatBytes(domain.TotalBytes, unitMode);
    public string ShareText { get; } = appTotalBytes > 0
        ? $"{domain.TotalBytes * 100.0 / appTotalBytes:0.0}%"
        : "0.0%";
    public int HitCount { get; } = domain.HitCount;
}

public sealed class ReportAppRowViewModel
{
    public ReportAppRowViewModel(AppTrafficSummary summary, long sessionTotalBytes, ByteUnitMode unitMode)
    {
        Summary = summary;
        AppKey = summary.AppKey;
        DisplayName = summary.DisplayName;
        IsService = summary.IsService;
        AllProcessesExited = summary.AllProcessesExited;
        RxBytes = summary.RxBytes;
        TxBytes = summary.TxBytes;
        TotalBytes = summary.TotalBytes;
        PeakBps = Math.Max(summary.PeakRxBps, summary.PeakTxBps);

        DownText = ByteFormatter.FormatBytes(summary.RxBytes, unitMode);
        UpText = ByteFormatter.FormatBytes(summary.TxBytes, unitMode);
        TotalText = ByteFormatter.FormatBytes(summary.TotalBytes, unitMode);
        PeakRateText = ByteFormatter.FormatRate(PeakBps, unitMode);
        SharePercent = sessionTotalBytes > 0 ? Math.Clamp(summary.TotalBytes * 100.0 / sessionTotalBytes, 0, 100) : 0;
        ShareText = $"{SharePercent:0.0}%";

        var tcpBytes = summary.TcpRxBytes + summary.TcpTxBytes;
        var udpBytes = summary.UdpRxBytes + summary.UdpTxBytes;
        var protoTotal = tcpBytes + udpBytes;
        TcpPercent = protoTotal > 0 ? tcpBytes * 100.0 / protoTotal : 0;
        UdpPercent = protoTotal > 0 ? udpBytes * 100.0 / protoTotal : 0;
        TcpText = $"{ByteFormatter.FormatBytes(tcpBytes, unitMode)} ({TcpPercent:0.0}%)";
        UdpText = $"{ByteFormatter.FormatBytes(udpBytes, unitMode)} ({UdpPercent:0.0}%)";

        var focusTotal = summary.ForegroundBytes + summary.BackgroundBytes;
        ForegroundPercent = focusTotal > 0 ? summary.ForegroundBytes * 100.0 / focusTotal : 0;
        BackgroundPercent = focusTotal > 0 ? summary.BackgroundBytes * 100.0 / focusTotal : 0;
        ForegroundText = $"{ByteFormatter.FormatBytes(summary.ForegroundBytes, unitMode)} ({ForegroundPercent:0.0}%)";
        BackgroundText = $"{ByteFormatter.FormatBytes(summary.BackgroundBytes, unitMode)} ({BackgroundPercent:0.0}%)";

        Domains = summary.Domains
            .Select(d => new ReportDomainRowViewModel(d, summary.TotalBytes, unitMode))
            .ToList();
    }

    public AppTrafficSummary Summary { get; }
    public string AppKey { get; }
    public string DisplayName { get; }
    public bool IsService { get; }
    public bool AllProcessesExited { get; }
    public long RxBytes { get; }
    public long TxBytes { get; }
    public long TotalBytes { get; }
    public long PeakBps { get; }
    public string DownText { get; }
    public string UpText { get; }
    public string TotalText { get; }
    public string PeakRateText { get; }
    public double SharePercent { get; }
    public string ShareText { get; }
    public double TcpPercent { get; }
    public double UdpPercent { get; }
    public string TcpText { get; }
    public string UdpText { get; }
    public double ForegroundPercent { get; }
    public double BackgroundPercent { get; }
    public string ForegroundText { get; }
    public string BackgroundText { get; }
    public IReadOnlyList<ReportDomainRowViewModel> Domains { get; }
}

public sealed class InspectorContributorRowViewModel(WindowAppContributor contributor, ByteUnitMode unitMode)
{
    public string DisplayName { get; } = contributor.DisplayName;
    public bool IsService { get; } = contributor.IsService;
    public string DownText { get; } = ByteFormatter.FormatBytes(contributor.RxBytes, unitMode);
    public string UpText { get; } = ByteFormatter.FormatBytes(contributor.TxBytes, unitMode);
    public string TotalText { get; } = ByteFormatter.FormatBytes(contributor.TotalBytes, unitMode);
    public string ShareText { get; } = $"{contributor.SharePercent:0.0}%";
}

public sealed partial class SessionReportViewModel : ObservableObject
{
    public ByteUnitMode UnitMode { get; set; } = ByteUnitMode.Decimal;

    private readonly ISessionRepository _repository;
    private readonly IReportExportService _exportService;
    private readonly List<ReportAppRowViewModel> _allApps = [];

    private SessionReport? _currentReport;

    public SessionReportViewModel(
        ISessionRepository repository,
        IReportExportService exportService)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(exportService);

        _repository = repository;
        _exportService = exportService;

        SortModes =
        [
            ReportAppSortMode.TotalBytes,
            ReportAppSortMode.DownloadBytes,
            ReportAppSortMode.UploadBytes,
            ReportAppSortMode.PeakRate,
            ReportAppSortMode.Name,
        ];
    }

    public SessionReport? CurrentReport => _currentReport;
    public ObservableCollection<ReportActionCardViewModel> TopActions { get; } = [];
    public ObservableCollection<ReportSpikeChipViewModel> Spikes { get; } = [];
    public ObservableCollection<ReportAppRowViewModel> Apps { get; } = [];
    public ObservableCollection<ReportActionCardViewModel> SelectedAppActions { get; } = [];
    public ObservableCollection<InspectorContributorRowViewModel> InspectorContributors { get; } = [];
    public ObservableCollection<string> InspectorForegroundTitles { get; } = [];
    public ObservableCollection<string> InspectorActions { get; } = [];
    public ObservableCollection<string> InspectorDomains { get; } = [];
    public IReadOnlyList<ReportAppSortMode> SortModes { get; }
    public IReadOnlyList<TimelinePoint> TimelinePoints { get; private set; } = [];
    public IReadOnlyList<SpikeEvent> RawSpikes { get; private set; } = [];

    public event Action? ReportLoaded;
    public event Action<int?, int?>? SelectedRangeChanged;
    public event Action? BackToLiveRequested;

    [ObservableProperty]
    private bool _hasReport;

    [ObservableProperty]
    private string _sessionTimestampText = string.Empty;

    [ObservableProperty]
    private string _statusBadgeText = "Completed";

    [ObservableProperty]
    private string _durationText = "00:00";

    [ObservableProperty]
    private string _adapterText = string.Empty;

    [ObservableProperty]
    private string _meteredBadgeText = "Unknown";

    [ObservableProperty]
    private string _totalBytesText = "0 B";

    [ObservableProperty]
    private string _totalBreakdownText = "↓ 0 B · ↑ 0 B";

    [ObservableProperty]
    private string _peakRateText = "0 B/s";

    [ObservableProperty]
    private string _alertsCountText = "0";

    [ObservableProperty]
    private string _sessionNote = string.Empty;

    [ObservableProperty]
    private string _feedbackText = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ReportAppSortMode _selectedSortMode = ReportAppSortMode.TotalBytes;

    [ObservableProperty]
    private ReportAppRowViewModel? _selectedApp;

    [ObservableProperty]
    private bool _hasSelection;

    [ObservableProperty]
    private string _inspectorRangeText = string.Empty;

    [ObservableProperty]
    private string _inspectorTotalsText = string.Empty;

    [ObservableProperty]
    private string _inspectorPeakText = string.Empty;

    public bool HasSpikes => Spikes.Count > 0;
    public bool HasTopActions => TopActions.Count > 0;
    public bool HasSelectedApp => SelectedApp is not null;

    partial void OnSearchTextChanged(string value)
    {
        SyncVisibleApps();
    }

    partial void OnSelectedSortModeChanged(ReportAppSortMode value)
    {
        SyncVisibleApps();
    }

    partial void OnSelectedAppChanged(ReportAppRowViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedApp));
        SelectedAppActions.Clear();

        if (value is null || _currentReport is null)
        {
            return;
        }

        var totalBytes = _currentReport.Session.TotalBytes;
        var rank = 1;
        foreach (var action in _currentReport.TopActions.Where(a => string.Equals(a.AppKey, value.AppKey, StringComparison.OrdinalIgnoreCase)))
        {
            SelectedAppActions.Add(new ReportActionCardViewModel(rank++, action, totalBytes, UnitMode));
        }
    }

    public void RefreshUnitFormatting()
    {
        if (_currentReport is not null)
        {
            LoadReport(_currentReport);
        }
    }

    public void LoadReport(SessionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        _currentReport = report;
        var s = report.Session;

        HasReport = true;
        SessionTimestampText = s.StartedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        StatusBadgeText = s.Status.ToString();
        DurationText = DurationFormatter.FormatElapsed(s.ActiveSeconds);
        AdapterText = s.AdapterName;
        MeteredBadgeText = s.WasMetered ? "Metered" : "Unmetered / Unknown";
        TotalBytesText = ByteFormatter.FormatBytes(s.TotalBytes, UnitMode);
        TotalBreakdownText = $"↓ {ByteFormatter.FormatBytes(s.TotalRxBytes, UnitMode)} · ↑ {ByteFormatter.FormatBytes(s.TotalTxBytes, UnitMode)}";
        PeakRateText = ByteFormatter.FormatRate(report.PeakTotalBps, UnitMode);
        AlertsCountText = report.Alerts.Count.ToString();
        SessionNote = s.Note;
        FeedbackText = string.Empty;

        TopActions.Clear();
        for (var i = 0; i < report.TopActions.Count; i++)
        {
            TopActions.Add(new ReportActionCardViewModel(i + 1, report.TopActions[i], s.TotalBytes, UnitMode));
        }

        OnPropertyChanged(nameof(HasTopActions));

        Spikes.Clear();
        foreach (var spike in report.Spikes)
        {
            Spikes.Add(new ReportSpikeChipViewModel(spike, UnitMode));
        }

        OnPropertyChanged(nameof(HasSpikes));

        _allApps.Clear();
        foreach (var app in report.Apps)
        {
            _allApps.Add(new ReportAppRowViewModel(app, s.TotalBytes, UnitMode));
        }

        SyncVisibleApps();
        SelectedApp = Apps.Count > 0 ? Apps[0] : null;

        TimelinePoints = report.Timeline
            .Select(static t => new TimelinePoint(t.SecondOffset, t.RxBytes / 1000.0, t.TxBytes / 1000.0))
            .ToList();
        RawSpikes = report.Spikes;

        ClearSelection();
        ReportLoaded?.Invoke();
    }

    public void InspectRange(int startSecond, int endSecond)
    {
        if (_currentReport is null)
        {
            return;
        }

        var inspection = TimeWindowInspector.Inspect(_currentReport, startSecond, endSecond);

        HasSelection = true;
        InspectorRangeText = $"{DurationFormatter.FormatElapsed(inspection.StartSecond)}–{DurationFormatter.FormatElapsed(inspection.EndSecond)} ({inspection.DurationSeconds}s)";
        InspectorTotalsText = $"{ByteFormatter.FormatBytes(inspection.TotalBytes, UnitMode)} (↓ {ByteFormatter.FormatBytes(inspection.TotalRxBytes, UnitMode)} · ↑ {ByteFormatter.FormatBytes(inspection.TotalTxBytes, UnitMode)})";
        InspectorPeakText = ByteFormatter.FormatRate(inspection.PeakBps, UnitMode);

        InspectorContributors.Clear();
        foreach (var contributor in inspection.Contributors)
        {
            InspectorContributors.Add(new InspectorContributorRowViewModel(contributor, UnitMode));
        }

        InspectorForegroundTitles.Clear();
        foreach (var title in inspection.ForegroundTitles)
        {
            InspectorForegroundTitles.Add(title);
        }

        InspectorActions.Clear();
        foreach (var action in inspection.OverlappingActions)
        {
            InspectorActions.Add($"{action.DisplayName} — {action.SummaryLabel}");
        }

        InspectorDomains.Clear();
        foreach (var domain in inspection.TopDomains)
        {
            InspectorDomains.Add($"{domain.DisplayLabel} ({ByteFormatter.FormatBytes(domain.TotalBytes, UnitMode)})");
        }

        foreach (var card in TopActions)
        {
            card.IsSelected = card.StartSecond == inspection.StartSecond && card.EndSecond == inspection.EndSecond;
        }

        SelectedRangeChanged?.Invoke(inspection.StartSecond, inspection.EndSecond);
    }

    [RelayCommand]
    private void SelectAction(ReportActionCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        InspectRange(card.StartSecond, card.EndSecond);
        var matchingApp = Apps.FirstOrDefault(a => string.Equals(a.AppKey, card.Segment.AppKey, StringComparison.OrdinalIgnoreCase));
        if (matchingApp is not null)
        {
            SelectedApp = matchingApp;
        }
    }

    [RelayCommand]
    private void SelectSpike(ReportSpikeChipViewModel? spike)
    {
        if (spike is null)
        {
            return;
        }

        InspectRange(spike.StartSecond, spike.EndSecond);
    }

    [RelayCommand]
    private void ClearSelection()
    {
        HasSelection = false;
        InspectorRangeText = string.Empty;
        InspectorTotalsText = string.Empty;
        InspectorPeakText = string.Empty;
        InspectorContributors.Clear();
        InspectorForegroundTitles.Clear();
        InspectorActions.Clear();
        InspectorDomains.Clear();

        foreach (var card in TopActions)
        {
            card.IsSelected = false;
        }

        SelectedRangeChanged?.Invoke(null, null);
    }

    [RelayCommand]
    private void SaveNote()
    {
        if (_currentReport is null)
        {
            return;
        }

        if (_currentReport.Session.Id > 0)
        {
            _repository.UpdateSessionNote(_currentReport.Session.Id, SessionNote);
        }

        _currentReport = _currentReport with
        {
            Session = _currentReport.Session with { Note = SessionNote },
        };
        FeedbackText = "Note saved.";
    }

    [RelayCommand]
    private void CopyMarkdown()
    {
        if (_currentReport is null)
        {
            return;
        }

        var markdown = ReportExporter.ExportMarkdown(_currentReport, UnitMode);
        _exportService.CopyTextToClipboard(markdown);
        FeedbackText = "Markdown summary copied to clipboard.";
    }

    [RelayCommand]
    private void ExportCsv()
    {
        if (_currentReport is null)
        {
            return;
        }

        var fileName = $"datameter-session-{_currentReport.Session.StartedAtUtc:yyyyMMdd-HHmmss}.csv";
        var path = _exportService.PromptSaveFile(fileName, "CSV files (*.csv)|*.csv|All files (*.*)|*.*");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var csv = ReportExporter.ExportCsv(_currentReport);
        _exportService.WriteAllText(path, csv);
        FeedbackText = $"CSV exported to {path}";
    }

    [RelayCommand]
    private void ExportJson()
    {
        if (_currentReport is null)
        {
            return;
        }

        var fileName = $"datameter-session-{_currentReport.Session.StartedAtUtc:yyyyMMdd-HHmmss}.json";
        var path = _exportService.PromptSaveFile(fileName, "JSON files (*.json)|*.json|All files (*.*)|*.*");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        var json = ReportExporter.ExportJson(_currentReport);
        _exportService.WriteAllText(path, json);
        FeedbackText = $"JSON exported to {path}";
    }

    [RelayCommand]
    private void BackToLive()
    {
        BackToLiveRequested?.Invoke();
    }

    private void SyncVisibleApps()
    {
        var query = SearchText.Trim();
        var hasQuery = query.Length > 0;

        var filtered = _allApps
            .Where(a => !hasQuery
                || a.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || a.AppKey.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        filtered.Sort((a, b) =>
        {
            var cmp = SelectedSortMode switch
            {
                ReportAppSortMode.DownloadBytes => b.RxBytes.CompareTo(a.RxBytes),
                ReportAppSortMode.UploadBytes => b.TxBytes.CompareTo(a.TxBytes),
                ReportAppSortMode.PeakRate => b.PeakBps.CompareTo(a.PeakBps),
                ReportAppSortMode.Name => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
                _ => b.TotalBytes.CompareTo(a.TotalBytes),
            };
            return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        Apps.Clear();
        foreach (var app in filtered)
        {
            Apps.Add(app);
        }
    }
}
