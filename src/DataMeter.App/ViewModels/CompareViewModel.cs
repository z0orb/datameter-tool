using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Comparison;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public enum CompareAppSortMode
{
    AbsDelta,
    DeltaDescending,
    SessionA,
    SessionB,
    Name,
}

public sealed class CompareSessionOptionViewModel
{
    public CompareSessionOptionViewModel(SessionRecord record, ByteUnitMode unitMode)
    {
        SessionId = record.Id;
        Record = record;
        var date = record.StartedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        var total = ByteFormatter.FormatBytes(record.TotalBytes, unitMode);
        var noteSuffix = string.IsNullOrWhiteSpace(record.Note) ? string.Empty : $" · {record.Note}";
        Label = $"#{record.Id} · {date} · {record.AdapterName} · {total}{noteSuffix}";
    }

    public long SessionId { get; }
    public SessionRecord Record { get; }
    public string Label { get; }

    public override string ToString() => Label;
}

public sealed class CompareCategoryRowViewModel
{
    public CompareCategoryRowViewModel(CategoryComparisonRow row, ByteUnitMode unitMode)
    {
        CategoryLabel = ReportActionCardViewModel.FormatCategory(row.Category);
        SessionAText = ByteFormatter.FormatBytes(row.SessionABytes, unitMode);
        SessionBText = ByteFormatter.FormatBytes(row.SessionBBytes, unitMode);
        DeltaBytes = row.DeltaBytes;
        DeltaText = FormatSignedBytes(row.DeltaBytes, unitMode);
        SessionARateText = FormatBytesPerHour(row.SessionABytesPerHour, unitMode);
        SessionBRateText = FormatBytesPerHour(row.SessionBBytesPerHour, unitMode);
        DeltaRateText = FormatSignedBytesPerHour(row.DeltaBytesPerHour, unitMode);
        IsIncrease = row.DeltaBytes > 0;
        IsDecrease = row.DeltaBytes < 0;
    }

    public string CategoryLabel { get; }
    public string SessionAText { get; }
    public string SessionBText { get; }
    public long DeltaBytes { get; }
    public string DeltaText { get; }
    public string SessionARateText { get; }
    public string SessionBRateText { get; }
    public string DeltaRateText { get; }
    public bool IsIncrease { get; }
    public bool IsDecrease { get; }

    internal static string FormatSignedBytes(long bytes, ByteUnitMode unitMode)
    {
        if (bytes == 0)
        {
            return ByteFormatter.FormatBytes(0, unitMode);
        }

        var sign = bytes > 0 ? "+" : "-";
        return $"{sign}{ByteFormatter.FormatBytes(Math.Abs(bytes), unitMode)}";
    }

    internal static string FormatBytesPerHour(double bytesPerHour, ByteUnitMode unitMode)
    {
        var rounded = (long)Math.Round(Math.Max(0.0, bytesPerHour));
        return $"{ByteFormatter.FormatBytes(rounded, unitMode)}/hr";
    }

    internal static string FormatSignedBytesPerHour(double bytesPerHour, ByteUnitMode unitMode)
    {
        var rounded = (long)Math.Round(bytesPerHour);
        if (rounded == 0)
        {
            return $"{ByteFormatter.FormatBytes(0, unitMode)}/hr";
        }

        var sign = rounded > 0 ? "+" : "-";
        return $"{sign}{ByteFormatter.FormatBytes(Math.Abs(rounded), unitMode)}/hr";
    }
}

public sealed class CompareAppRowViewModel
{
    public CompareAppRowViewModel(AppComparisonRow row, ByteUnitMode unitMode)
    {
        AppKey = row.AppKey;
        DisplayName = row.DisplayName;
        IsService = row.IsService;
        SessionABytes = row.SessionABytes;
        SessionBBytes = row.SessionBBytes;
        DeltaBytes = row.DeltaBytes;
        SessionAText = ByteFormatter.FormatBytes(row.SessionABytes, unitMode);
        SessionBText = ByteFormatter.FormatBytes(row.SessionBBytes, unitMode);
        DeltaText = CompareCategoryRowViewModel.FormatSignedBytes(row.DeltaBytes, unitMode);
        SessionARateText = CompareCategoryRowViewModel.FormatBytesPerHour(row.SessionABytesPerHour, unitMode);
        SessionBRateText = CompareCategoryRowViewModel.FormatBytesPerHour(row.SessionBBytesPerHour, unitMode);
        DeltaRateText = CompareCategoryRowViewModel.FormatSignedBytesPerHour(row.DeltaBytesPerHour, unitMode);
        IsIncrease = row.DeltaBytes > 0;
        IsDecrease = row.DeltaBytes < 0;
    }

    public string AppKey { get; }
    public string DisplayName { get; }
    public bool IsService { get; }
    public long SessionABytes { get; }
    public long SessionBBytes { get; }
    public long DeltaBytes { get; }
    public string SessionAText { get; }
    public string SessionBText { get; }
    public string DeltaText { get; }
    public string SessionARateText { get; }
    public string SessionBRateText { get; }
    public string DeltaRateText { get; }
    public bool IsIncrease { get; }
    public bool IsDecrease { get; }
}

public sealed partial class CompareViewModel : ObservableObject
{
    private readonly ISessionRepository _repository;
    private readonly List<CompareAppRowViewModel> _allApps = [];
    private bool _updatingSelections;
    private ByteUnitMode _unitMode = ByteUnitMode.Decimal;

    public CompareViewModel(ISessionRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;

        SortModes =
        [
            CompareAppSortMode.AbsDelta,
            CompareAppSortMode.DeltaDescending,
            CompareAppSortMode.SessionA,
            CompareAppSortMode.SessionB,
            CompareAppSortMode.Name,
        ];
    }

    public ObservableCollection<CompareSessionOptionViewModel> SessionOptions { get; } = [];
    public ObservableCollection<CompareCategoryRowViewModel> Categories { get; } = [];
    public ObservableCollection<CompareAppRowViewModel> Apps { get; } = [];
    public IReadOnlyList<CompareAppSortMode> SortModes { get; }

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
            Refresh();
        }
    }

    [ObservableProperty]
    private CompareSessionOptionViewModel? _selectedSessionA;

    [ObservableProperty]
    private CompareSessionOptionViewModel? _selectedSessionB;

    [ObservableProperty]
    private bool _hasComparison;

    [ObservableProperty]
    private string _emptyStateMessage = "Record at least two sessions to compare them side by side.";

    [ObservableProperty]
    private string _totalAText = "0 B";

    [ObservableProperty]
    private string _totalBText = "0 B";

    [ObservableProperty]
    private string _deltaTotalText = "0 B";

    [ObservableProperty]
    private string _deltaTotalPercentText = string.Empty;

    [ObservableProperty]
    private string _rateAText = "0 B/hr";

    [ObservableProperty]
    private string _rateBText = "0 B/hr";

    [ObservableProperty]
    private string _deltaRateText = "0 B/hr";

    [ObservableProperty]
    private string _deltaRatePercentText = string.Empty;

    [ObservableProperty]
    private string _downUpAText = "↓ 0 B · ↑ 0 B";

    [ObservableProperty]
    private string _downUpBText = "↓ 0 B · ↑ 0 B";

    [ObservableProperty]
    private string _metaAText = string.Empty;

    [ObservableProperty]
    private string _metaBText = string.Empty;

    [ObservableProperty]
    private bool _isTotalIncrease;

    [ObservableProperty]
    private bool _isTotalDecrease;

    [ObservableProperty]
    private bool _isRateIncrease;

    [ObservableProperty]
    private bool _isRateDecrease;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private CompareAppSortMode _selectedSortMode = CompareAppSortMode.AbsDelta;

    partial void OnSelectedSessionAChanged(CompareSessionOptionViewModel? value)
    {
        if (!_updatingSelections)
        {
            RunComparison();
        }
    }

    partial void OnSelectedSessionBChanged(CompareSessionOptionViewModel? value)
    {
        if (!_updatingSelections)
        {
            RunComparison();
        }
    }

    partial void OnSearchTextChanged(string value)
    {
        SyncVisibleApps();
    }

    partial void OnSelectedSortModeChanged(CompareAppSortMode value)
    {
        SyncVisibleApps();
    }

    [RelayCommand]
    public void Refresh()
    {
        var prevIdA = SelectedSessionA?.SessionId;
        var prevIdB = SelectedSessionB?.SessionId;
        var sessions = _repository.ListSessions();

        _updatingSelections = true;
        try
        {
            SessionOptions.Clear();
            foreach (var record in sessions)
            {
                SessionOptions.Add(new CompareSessionOptionViewModel(record, _unitMode));
            }

            if (SessionOptions.Count >= 2)
            {
                var optA = prevIdA.HasValue
                    ? SessionOptions.FirstOrDefault(o => o.SessionId == prevIdA.Value)
                    : null;
                var optB = prevIdB.HasValue
                    ? SessionOptions.FirstOrDefault(o => o.SessionId == prevIdB.Value)
                    : null;

                SelectedSessionA = optA ?? SessionOptions[1];
                SelectedSessionB = optB ?? SessionOptions[0];
            }
            else if (SessionOptions.Count == 1)
            {
                SelectedSessionA = SessionOptions[0];
                SelectedSessionB = null;
            }
            else
            {
                SelectedSessionA = null;
                SelectedSessionB = null;
            }
        }
        finally
        {
            _updatingSelections = false;
        }

        RunComparison();
    }

    public void SelectSessionForComparison(long sessionId)
    {
        if (SessionOptions.Count == 0)
        {
            Refresh();
        }

        var match = SessionOptions.FirstOrDefault(o => o.SessionId == sessionId);
        if (match is null)
        {
            return;
        }

        _updatingSelections = true;
        try
        {
            SelectedSessionB = match;
            if (SelectedSessionA is null || SelectedSessionA.SessionId == match.SessionId)
            {
                SelectedSessionA = SessionOptions.FirstOrDefault(o => o.SessionId != match.SessionId);
            }
        }
        finally
        {
            _updatingSelections = false;
        }

        RunComparison();
    }

    [RelayCommand]
    private void SwapSessions()
    {
        if (SelectedSessionA is null || SelectedSessionB is null)
        {
            return;
        }

        _updatingSelections = true;
        try
        {
            (SelectedSessionA, SelectedSessionB) = (SelectedSessionB, SelectedSessionA);
        }
        finally
        {
            _updatingSelections = false;
        }

        RunComparison();
    }

    private void RunComparison()
    {
        Categories.Clear();
        _allApps.Clear();
        Apps.Clear();

        if (SessionOptions.Count < 2)
        {
            HasComparison = false;
            EmptyStateMessage = "Record at least two sessions to compare them side by side.";
            return;
        }

        if (SelectedSessionA is null || SelectedSessionB is null)
        {
            HasComparison = false;
            EmptyStateMessage = "Select both Session A and Session B to compare.";
            return;
        }

        if (SelectedSessionA.SessionId == SelectedSessionB.SessionId)
        {
            HasComparison = false;
            EmptyStateMessage = "Select two different sessions to see deltas.";
            return;
        }

        var reportA = _repository.GetSessionReport(SelectedSessionA.SessionId);
        var reportB = _repository.GetSessionReport(SelectedSessionB.SessionId);
        if (reportA is null || reportB is null)
        {
            HasComparison = false;
            EmptyStateMessage = "One of the selected sessions could not be loaded.";
            return;
        }

        var comparison = SessionComparer.Compare(reportA, reportB);
        var summary = comparison.Summary;

        TotalAText = ByteFormatter.FormatBytes(summary.SessionATotalBytes, _unitMode);
        TotalBText = ByteFormatter.FormatBytes(summary.SessionBTotalBytes, _unitMode);
        DeltaTotalText = CompareCategoryRowViewModel.FormatSignedBytes(summary.DeltaTotalBytes, _unitMode);
        DeltaTotalPercentText = FormatDeltaPercent(summary.DeltaTotalPercent);
        IsTotalIncrease = summary.DeltaTotalBytes > 0;
        IsTotalDecrease = summary.DeltaTotalBytes < 0;

        RateAText = CompareCategoryRowViewModel.FormatBytesPerHour(summary.SessionABytesPerHour, _unitMode);
        RateBText = CompareCategoryRowViewModel.FormatBytesPerHour(summary.SessionBBytesPerHour, _unitMode);
        DeltaRateText = CompareCategoryRowViewModel.FormatSignedBytesPerHour(summary.DeltaBytesPerHour, _unitMode);
        DeltaRatePercentText = FormatDeltaPercent(summary.DeltaBytesPerHourPercent);
        IsRateIncrease = summary.DeltaBytesPerHour > 0.5;
        IsRateDecrease = summary.DeltaBytesPerHour < -0.5;

        DownUpAText = $"↓ {ByteFormatter.FormatBytes(summary.SessionARxBytes, _unitMode)} · ↑ {ByteFormatter.FormatBytes(summary.SessionATxBytes, _unitMode)}";
        DownUpBText = $"↓ {ByteFormatter.FormatBytes(summary.SessionBRxBytes, _unitMode)} · ↑ {ByteFormatter.FormatBytes(summary.SessionBTxBytes, _unitMode)}";

        MetaAText = $"{DurationFormatter.FormatElapsed(summary.SessionA.ActiveSeconds)} · {summary.SessionA.AdapterName}";
        MetaBText = $"{DurationFormatter.FormatElapsed(summary.SessionB.ActiveSeconds)} · {summary.SessionB.AdapterName}";

        foreach (var category in comparison.Categories)
        {
            Categories.Add(new CompareCategoryRowViewModel(category, _unitMode));
        }

        foreach (var app in comparison.Apps)
        {
            _allApps.Add(new CompareAppRowViewModel(app, _unitMode));
        }

        SyncVisibleApps();
        HasComparison = true;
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

        filtered.Sort(CompareRows);

        Apps.Clear();
        foreach (var row in filtered)
        {
            Apps.Add(row);
        }
    }

    private int CompareRows(CompareAppRowViewModel a, CompareAppRowViewModel b)
    {
        var cmp = SelectedSortMode switch
        {
            CompareAppSortMode.DeltaDescending => b.DeltaBytes.CompareTo(a.DeltaBytes),
            CompareAppSortMode.SessionA => b.SessionABytes.CompareTo(a.SessionABytes),
            CompareAppSortMode.SessionB => b.SessionBBytes.CompareTo(a.SessionBBytes),
            CompareAppSortMode.Name => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
            _ => Math.Abs(b.DeltaBytes).CompareTo(Math.Abs(a.DeltaBytes)),
        };

        return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatDeltaPercent(double? percent)
    {
        if (!percent.HasValue)
        {
            return "new";
        }

        var value = percent.Value;
        if (Math.Abs(value) < 0.05)
        {
            return "0.0%";
        }

        var sign = value > 0 ? "+" : string.Empty;
        return $"{sign}{value:0.0}%";
    }
}
