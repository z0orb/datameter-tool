using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.App.Services;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public sealed partial class HistorySessionRowViewModel : ObservableObject
{
    public HistorySessionRowViewModel(SessionRecord record, ByteUnitMode unitMode)
    {
        ArgumentNullException.ThrowIfNull(record);
        Record = record;
        Id = record.Id;
        TimestampText = record.StartedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        DurationText = DurationFormatter.FormatElapsed(record.ActiveSeconds);
        AdapterName = record.AdapterName;
        AdapterKindLabel = record.AdapterKind switch
        {
            AdapterKind.Wifi => "Wi-Fi",
            AdapterKind.UsbTethering => "USB Tether",
            AdapterKind.Ethernet => "Ethernet",
            AdapterKind.MobileBroadband => "Mobile",
            AdapterKind.Vpn => "VPN",
            AdapterKind.Virtual => "Virtual",
            _ => "Other",
        };
        WasMetered = record.WasMetered;
        MeteredBadgeText = record.WasMetered ? "Metered" : "Unmetered";
        TotalBytesText = ByteFormatter.FormatBytes(record.TotalBytes, unitMode);
        DownUpText = $"↓ {ByteFormatter.FormatBytes(record.TotalRxBytes, unitMode)} · ↑ {ByteFormatter.FormatBytes(record.TotalTxBytes, unitMode)}";
        TopAppText = string.IsNullOrWhiteSpace(record.TopAppName) ? "—" : record.TopAppName;
        StatusText = record.Status.ToString();
        _note = record.Note;
    }

    public SessionRecord Record { get; private set; }
    public long Id { get; }
    public string TimestampText { get; }
    public string DurationText { get; }
    public string AdapterName { get; }
    public string AdapterKindLabel { get; }
    public bool WasMetered { get; }
    public string MeteredBadgeText { get; }
    public string TotalBytesText { get; }
    public string DownUpText { get; }
    public string TopAppText { get; }
    public string StatusText { get; }

    [ObservableProperty]
    private string _note;

    public void UpdateNote(string note)
    {
        Note = note;
        Record = Record with { Note = note };
    }
}

public sealed partial class HistoryViewModel : ObservableObject
{
    public const string AllAdaptersFilter = "All Adapters";

    private readonly ISessionRepository _repository;
    private readonly IConfirmationDialogService _confirmationService;
    private readonly List<SessionRecord> _allRecords = [];
    private bool _updatingFilters;
    private ByteUnitMode _unitMode = ByteUnitMode.Decimal;

    public HistoryViewModel(
        ISessionRepository repository,
        IConfirmationDialogService confirmationService)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(confirmationService);

        _repository = repository;
        _confirmationService = confirmationService;
        AdapterFilterOptions.Add(AllAdaptersFilter);
    }

    public ObservableCollection<HistorySessionRowViewModel> Sessions { get; } = [];
    public ObservableCollection<string> AdapterFilterOptions { get; } = [];

    public event Action<SessionReport>? OpenReportRequested;
    public event Action<long>? CompareSessionRequested;
    public event Action? HistoryChanged;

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
            ApplyFilters();
        }
    }

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedAdapterFilter = AllAdaptersFilter;

    [ObservableProperty]
    private bool _meteredOnly;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedSession))]
    [NotifyCanExecuteChangedFor(nameof(OpenReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(CompareWithSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveNoteCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSessionCommand))]
    private HistorySessionRowViewModel? _selectedSession;

    [ObservableProperty]
    private string _editingNote = string.Empty;

    [ObservableProperty]
    private string _sessionCountText = "0 sessions";

    [ObservableProperty]
    private string _feedbackText = string.Empty;

    public bool HasSelectedSession => SelectedSession is not null;

    partial void OnSearchTextChanged(string value)
    {
        if (!_updatingFilters)
        {
            ApplyFilters();
        }
    }

    partial void OnSelectedAdapterFilterChanged(string value)
    {
        if (!_updatingFilters)
        {
            ApplyFilters();
        }
    }

    partial void OnMeteredOnlyChanged(bool value)
    {
        if (!_updatingFilters)
        {
            ApplyFilters();
        }
    }

    partial void OnSelectedSessionChanged(HistorySessionRowViewModel? value)
    {
        EditingNote = value?.Note ?? string.Empty;
        FeedbackText = string.Empty;
    }

    [RelayCommand]
    public void Refresh()
    {
        var previousSelectedId = SelectedSession?.Id;
        var previousAdapterFilter = SelectedAdapterFilter;

        _allRecords.Clear();
        _allRecords.AddRange(_repository.ListSessions());

        _updatingFilters = true;
        try
        {
            AdapterFilterOptions.Clear();
            AdapterFilterOptions.Add(AllAdaptersFilter);

            var adapterNames = _allRecords
                .Select(static r => r.AdapterName)
                .Where(static n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase);

            foreach (var name in adapterNames)
            {
                AdapterFilterOptions.Add(name);
            }

            SelectedAdapterFilter = AdapterFilterOptions.Contains(previousAdapterFilter)
                ? previousAdapterFilter
                : AllAdaptersFilter;
        }
        finally
        {
            _updatingFilters = false;
        }

        ApplyFilters(previousSelectedId);
        FeedbackText = string.Empty;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedSession))]
    private void OpenReport()
    {
        if (SelectedSession is null)
        {
            return;
        }

        var report = _repository.GetSessionReport(SelectedSession.Id);
        if (report is null)
        {
            FeedbackText = "Session not found.";
            return;
        }

        OpenReportRequested?.Invoke(report);
    }

    [RelayCommand(CanExecute = nameof(HasSelectedSession))]
    private void CompareWithSelected()
    {
        if (SelectedSession is null)
        {
            return;
        }

        CompareSessionRequested?.Invoke(SelectedSession.Id);
    }

    [RelayCommand(CanExecute = nameof(HasSelectedSession))]
    private void SaveNote()
    {
        if (SelectedSession is null)
        {
            return;
        }

        var trimmed = EditingNote.Trim();
        _repository.UpdateSessionNote(SelectedSession.Id, trimmed);
        SelectedSession.UpdateNote(trimmed);

        var index = _allRecords.FindIndex(r => r.Id == SelectedSession.Id);
        if (index >= 0)
        {
            _allRecords[index] = _allRecords[index] with { Note = trimmed };
        }

        FeedbackText = "Note saved.";
        HistoryChanged?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(HasSelectedSession))]
    private void DeleteSession()
    {
        if (SelectedSession is null)
        {
            return;
        }

        var target = SelectedSession;
        var confirmed = _confirmationService.Confirm(
            "Delete Session",
            $"Delete session from {target.TimestampText} ({target.TotalBytesText})? This cannot be undone.");
        if (!confirmed)
        {
            return;
        }

        _repository.DeleteSession(target.Id);
        _allRecords.RemoveAll(r => r.Id == target.Id);
        Sessions.Remove(target);
        SelectedSession = Sessions.Count > 0 ? Sessions[0] : null;
        UpdateSessionCount();
        FeedbackText = "Session deleted.";
        HistoryChanged?.Invoke();
    }

    private void ApplyFilters(long? preferredSelectedId = null)
    {
        var query = SearchText.Trim();
        var hasQuery = query.Length > 0;
        var adapterFilter = SelectedAdapterFilter;
        var filterByAdapter = !string.IsNullOrEmpty(adapterFilter)
            && !string.Equals(adapterFilter, AllAdaptersFilter, StringComparison.OrdinalIgnoreCase);

        var selectedId = preferredSelectedId ?? SelectedSession?.Id;
        Sessions.Clear();

        foreach (var record in _allRecords)
        {
            if (MeteredOnly && !record.WasMetered)
            {
                continue;
            }

            if (filterByAdapter && !string.Equals(record.AdapterName, adapterFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (hasQuery
                && !record.Note.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !record.AdapterName.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !(record.TopAppName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                && !record.Status.ToString().Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Sessions.Add(new HistorySessionRowViewModel(record, _unitMode));
        }

        SelectedSession = selectedId.HasValue
            ? Sessions.FirstOrDefault(s => s.Id == selectedId.Value) ?? Sessions.FirstOrDefault()
            : Sessions.FirstOrDefault();

        UpdateSessionCount();
    }

    private void UpdateSessionCount()
    {
        var count = Sessions.Count;
        SessionCountText = count == 1 ? "1 session" : $"{count} sessions";
    }
}
