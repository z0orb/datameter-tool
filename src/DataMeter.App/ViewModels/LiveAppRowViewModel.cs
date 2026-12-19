using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public sealed partial class LiveAppRowViewModel : ObservableObject
{
    private readonly Dictionary<(int Pid, long StartTimeTicks), LiveProcessRowViewModel> _processesByKey = new();

    public LiveAppRowViewModel(
        AppTrafficSummary summary,
        ImageSource? icon,
        long sessionTotalBytes,
        ByteUnitMode unitMode)
    {
        ArgumentNullException.ThrowIfNull(summary);

        AppKey = summary.AppKey;
        DisplayName = summary.DisplayName;
        ExecutablePath = summary.ExecutablePath;
        IsService = summary.IsService;
        ServiceNamesSummary = summary.ServiceNames.Count > 0
            ? string.Join(", ", summary.ServiceNames)
            : string.Empty;
        Icon = icon;

        Update(summary, sessionTotalBytes, unitMode);
    }

    public string AppKey { get; }
    public string DisplayName { get; }
    public string ExecutablePath { get; }
    public bool IsService { get; }
    public string ServiceNamesSummary { get; }
    public ImageSource? Icon { get; }

    public ObservableCollection<LiveProcessRowViewModel> Processes { get; } = [];

    [ObservableProperty]
    private long _rxBytes;

    [ObservableProperty]
    private long _txBytes;

    [ObservableProperty]
    private long _totalBytes;

    [ObservableProperty]
    private long _rateRxBps;

    [ObservableProperty]
    private long _rateTxBps;

    [ObservableProperty]
    private long _rateTotalBps;

    [ObservableProperty]
    private double _sharePercent;

    [ObservableProperty]
    private bool _allProcessesExited;

    [ObservableProperty]
    private int _processCount;

    [ObservableProperty]
    private bool _isMultiProcess;

    [ObservableProperty]
    private string _processCountBadge = string.Empty;

    [ObservableProperty]
    private string _liveDownText = "0 B/s";

    [ObservableProperty]
    private string _liveUpText = "0 B/s";

    [ObservableProperty]
    private string _totalDownText = "0 B";

    [ObservableProperty]
    private string _totalUpText = "0 B";

    [ObservableProperty]
    private string _totalText = "0 B";

    [ObservableProperty]
    private string _sharePercentText = "0.0%";

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded()
    {
        IsExpanded = !IsExpanded;
    }

    public void Update(AppTrafficSummary summary, long sessionTotalBytes, ByteUnitMode unitMode)
    {
        ArgumentNullException.ThrowIfNull(summary);

        RxBytes = summary.RxBytes;
        TxBytes = summary.TxBytes;
        TotalBytes = summary.TotalBytes;
        RateRxBps = summary.RateRxBps;
        RateTxBps = summary.RateTxBps;
        RateTotalBps = summary.RateTotalBps;
        SharePercent = sessionTotalBytes > 0
            ? Math.Clamp(summary.TotalBytes * 100.0 / sessionTotalBytes, 0.0, 100.0)
            : 0.0;
        AllProcessesExited = summary.AllProcessesExited;

        LiveDownText = ByteFormatter.FormatRate(summary.RateRxBps, unitMode);
        LiveUpText = ByteFormatter.FormatRate(summary.RateTxBps, unitMode);
        TotalDownText = ByteFormatter.FormatBytes(summary.RxBytes, unitMode);
        TotalUpText = ByteFormatter.FormatBytes(summary.TxBytes, unitMode);
        TotalText = ByteFormatter.FormatBytes(summary.TotalBytes, unitMode);
        SharePercentText = $"{SharePercent:0.0}%";

        SyncProcesses(summary.Processes, unitMode);
    }

    private void SyncProcesses(IReadOnlyList<ProcessTrafficSnapshot> snapshots, ByteUnitMode unitMode)
    {
        var activeKeys = new HashSet<(int Pid, long StartTimeTicks)>(snapshots.Count);
        var orderedRows = new List<LiveProcessRowViewModel>(snapshots.Count);

        foreach (var snapshot in snapshots)
        {
            var key = (snapshot.ProcessId, snapshot.StartTimeTicks);
            activeKeys.Add(key);

            if (_processesByKey.TryGetValue(key, out var existing))
            {
                existing.Update(snapshot, unitMode);
                orderedRows.Add(existing);
            }
            else
            {
                var created = new LiveProcessRowViewModel(snapshot, unitMode);
                _processesByKey[key] = created;
                orderedRows.Add(created);
            }
        }

        // Remove stale entries no longer present in the snapshot.
        for (var i = Processes.Count - 1; i >= 0; i--)
        {
            var row = Processes[i];
            var key = (row.ProcessId, row.StartTimeTicks);
            if (!activeKeys.Contains(key))
            {
                Processes.RemoveAt(i);
                _processesByKey.Remove(key);
            }
        }

        orderedRows.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : a.ProcessId.CompareTo(b.ProcessId);
        });

        for (var targetIndex = 0; targetIndex < orderedRows.Count; targetIndex++)
        {
            var item = orderedRows[targetIndex];
            var currentIndex = Processes.IndexOf(item);
            if (currentIndex < 0)
            {
                Processes.Insert(targetIndex, item);
            }
            else if (currentIndex != targetIndex)
            {
                Processes.Move(currentIndex, targetIndex);
            }
        }

        ProcessCount = Processes.Count;
        IsMultiProcess = ProcessCount > 1;
        ProcessCountBadge = IsMultiProcess ? $"{ProcessCount} PIDs" : string.Empty;
    }
}
