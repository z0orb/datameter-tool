using CommunityToolkit.Mvvm.ComponentModel;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public sealed partial class LiveProcessRowViewModel : ObservableObject
{
    public LiveProcessRowViewModel(ProcessTrafficSnapshot snapshot, ByteUnitMode unitMode)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ProcessId = snapshot.ProcessId;
        StartTimeTicks = snapshot.StartTimeTicks;
        Update(snapshot, unitMode);
    }

    public int ProcessId { get; }
    public long StartTimeTicks { get; }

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
    private bool _exited;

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
    private string _statusText = "Active";

    public void Update(ProcessTrafficSnapshot snapshot, ByteUnitMode unitMode)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        RxBytes = snapshot.RxBytes;
        TxBytes = snapshot.TxBytes;
        TotalBytes = snapshot.RxBytes + snapshot.TxBytes;
        RateRxBps = snapshot.RateRxBps;
        RateTxBps = snapshot.RateTxBps;
        Exited = snapshot.Exited;

        LiveDownText = ByteFormatter.FormatRate(snapshot.RateRxBps, unitMode);
        LiveUpText = ByteFormatter.FormatRate(snapshot.RateTxBps, unitMode);
        TotalDownText = ByteFormatter.FormatBytes(snapshot.RxBytes, unitMode);
        TotalUpText = ByteFormatter.FormatBytes(snapshot.TxBytes, unitMode);
        TotalText = ByteFormatter.FormatBytes(TotalBytes, unitMode);
        StatusText = snapshot.Exited ? "Exited" : "Active";
    }
}
