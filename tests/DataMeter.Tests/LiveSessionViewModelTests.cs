using System.Net;
using System.Windows.Media;
using DataMeter.App.Services;
using DataMeter.App.ViewModels;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class LiveSessionViewModelTests
{
    [Fact]
    public void AdapterDropdown_FormatsLabels_ExcludesLoopback_AndPreservesSelectionOnRefresh()
    {
        var wifi = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, true, true, "PhoneHotspot", MeteredStatus.Metered, "192.168.43.10");
        var usb = MakeAdapter("usb-1", "Ethernet 2", AdapterKind.UsbTethering, true, true, null, MeteredStatus.Unmetered, "192.168.42.50");
        var loopback = MakeAdapter("lo-1", "Loopback", AdapterKind.Loopback, true, false, null, MeteredStatus.Unknown, "127.0.0.1");
        var vEth = MakeAdapter("veth-1", "vEthernet (Default Switch)", AdapterKind.Virtual, true, false, null, MeteredStatus.Unknown, "172.20.0.1");

        using var harness = new TestHarness([wifi, loopback, usb, vEth]);

        var labels = harness.ViewModel.AdapterOptions.Select(a => a.DisplayLabel).ToList();
        Assert.Equal(4, labels.Count);
        Assert.Equal("All Internet Adapters", labels[0]);
        Assert.Equal("Wi-Fi — PhoneHotspot", labels[1]);
        Assert.Equal("Ethernet 2 [USB Tethering]", labels[2]);
        Assert.Equal("vEthernet (Default Switch) (Virtual)", labels[3]);

        // Select USB tethering, then push updated adapter list; selection should stick.
        harness.ViewModel.SelectedAdapter = harness.ViewModel.AdapterOptions[2];
        var updatedUsb = usb with { LocalAddresses = [IpAddressKey.FromIPAddress(IPAddress.Parse("192.168.42.99"))] };
        harness.AdapterMonitor.PushAdapters([wifi, updatedUsb]);

        Assert.NotNull(harness.ViewModel.SelectedAdapter);
        Assert.Equal("usb-1", harness.ViewModel.SelectedAdapter.AdapterId);
    }

    [Fact]
    public void MeteredBadge_AndSettingsUri_ReflectSelectedAdapterAndAllInternetMode()
    {
        var wifi = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, true, true, "MyHotspot", MeteredStatus.Metered, "192.168.43.10");
        var usb = MakeAdapter("usb-1", "Ethernet 2", AdapterKind.UsbTethering, true, true, null, MeteredStatus.Unmetered, "192.168.42.50");

        using var harness = new TestHarness([wifi, usb]);

        // All Internet Adapters: any active unmetered adapter warns user.
        Assert.Equal(MeteredStatus.Unmetered, harness.ViewModel.MeteredStatus);
        Assert.Contains("Unmetered", harness.ViewModel.MeteredBadgeText);
        harness.ViewModel.OpenMeteredSettingsCommand.Execute(null);
        Assert.Equal("ms-settings:network-wifi", harness.SettingsLauncher.LastUri);

        // Selecting metered Wi-Fi updates badge and URI.
        harness.ViewModel.SelectedAdapter = harness.ViewModel.AdapterOptions.Single(o => o.AdapterId == "wifi-1");
        Assert.Equal(MeteredStatus.Metered, harness.ViewModel.MeteredStatus);
        Assert.Equal("Metered", harness.ViewModel.MeteredBadgeText);
        harness.ViewModel.OpenMeteredSettingsCommand.Execute(null);
        Assert.Equal("ms-settings:network-wifi", harness.SettingsLauncher.LastUri);

        // Selecting USB tethering opens Ethernet settings URI.
        harness.ViewModel.SelectedAdapter = harness.ViewModel.AdapterOptions.Single(o => o.AdapterId == "usb-1");
        Assert.Equal(MeteredStatus.Unmetered, harness.ViewModel.MeteredStatus);
        harness.ViewModel.OpenMeteredSettingsCommand.Execute(null);
        Assert.Equal("ms-settings:network-ethernet", harness.SettingsLauncher.LastUri);
    }

    [Fact]
    public void SessionLifecycle_StartPauseResumeStop_FreezesTrafficWhilePaused()
    {
        var wifi = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, true, true, "Hotspot", MeteredStatus.Metered, "192.168.1.50");
        using var harness = new TestHarness([wifi]);

        harness.MetadataResolver.Register(100, @"C:\Apps\Thorium.exe", "Thorium Browser");

        Assert.True(harness.ViewModel.CanStart);
        Assert.False(harness.ViewModel.CanPause);
        Assert.False(harness.ViewModel.CanResume);
        Assert.False(harness.ViewModel.CanStop);

        harness.ViewModel.StartSessionCommand.Execute(null);
        Assert.Equal(SessionState.Running, harness.ViewModel.SessionState);
        Assert.Equal("Logging", harness.ViewModel.SessionStateLabel);
        Assert.True(harness.ViewModel.CanPause);
        Assert.True(harness.ViewModel.CanStop);

        harness.CaptureSource.Emit(100, 1_500_000, TrafficDirection.Inbound, "192.168.1.50", "8.8.8.8");
        harness.Controller.AdvanceOneSecond();

        Assert.Equal("00:01", harness.ViewModel.ElapsedText);
        Assert.Equal("1.50 MB", harness.ViewModel.TotalBytesText);
        Assert.Single(harness.ViewModel.TimelineHistory);

        // Pause: traffic emitted while paused is ignored.
        harness.ViewModel.PauseSessionCommand.Execute(null);
        Assert.Equal(SessionState.Paused, harness.ViewModel.SessionState);
        Assert.True(harness.ViewModel.CanResume);
        Assert.False(harness.ViewModel.CanPause);

        harness.CaptureSource.Emit(100, 5_000_000, TrafficDirection.Inbound, "192.168.1.50", "8.8.8.8");
        Assert.Null(harness.Controller.AdvanceOneSecond());
        Assert.Equal("00:01", harness.ViewModel.ElapsedText);
        Assert.Equal("1.50 MB", harness.ViewModel.TotalBytesText);

        // Resume & continue counting.
        harness.ViewModel.ResumeSessionCommand.Execute(null);
        Assert.Equal(SessionState.Running, harness.ViewModel.SessionState);
        harness.CaptureSource.Emit(100, 500_000, TrafficDirection.Outbound, "192.168.1.50", "8.8.8.8");
        harness.Controller.AdvanceOneSecond();

        Assert.Equal("00:02", harness.ViewModel.ElapsedText);
        Assert.Equal("2.00 MB", harness.ViewModel.TotalBytesText);

        // Stop freezes final state.
        harness.ViewModel.StopSessionCommand.Execute(null);
        Assert.Equal(SessionState.Stopped, harness.ViewModel.SessionState);
        Assert.True(harness.ViewModel.CanStart);
        Assert.False(harness.ViewModel.CanStop);
    }

    [Fact]
    public void LiveRows_ReuseInstancesInPlace_PreserveExpansion_TrackMultiProcessAndServiceFlags()
    {
        var wifi = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, true, true, "Hotspot", MeteredStatus.Metered, "192.168.1.50");
        using var harness = new TestHarness([wifi]);

        harness.MetadataResolver.Register(100, @"C:\Apps\Thorium.exe", "Thorium Browser");
        harness.MetadataResolver.Register(101, @"C:\Apps\Thorium.exe", "Thorium Browser");
        harness.MetadataResolver.Register(200, @"C:\Windows\System32\svchost.exe", "Windows Update (wuauserv)", isService: true, ["Windows Update (wuauserv)"]);

        harness.ViewModel.StartSessionCommand.Execute(null);
        harness.CaptureSource.Emit(100, 200_000, TrafficDirection.Inbound, "192.168.1.50", "8.8.8.8");
        harness.CaptureSource.Emit(101, 100_000, TrafficDirection.Inbound, "192.168.1.50", "8.8.8.8");
        harness.CaptureSource.Emit(200, 50_000, TrafficDirection.Inbound, "192.168.1.50", "13.107.4.50");
        harness.Controller.AdvanceOneSecond();

        Assert.Equal(2, harness.ViewModel.Apps.Count);
        var browserRow = harness.ViewModel.Apps[0];
        var serviceRow = harness.ViewModel.Apps[1];

        Assert.Equal("Thorium Browser", browserRow.DisplayName);
        Assert.True(browserRow.IsMultiProcess);
        Assert.Equal("2 PIDs", browserRow.ProcessCountBadge);
        Assert.Equal(2, browserRow.Processes.Count);
        Assert.True(serviceRow.IsService);

        browserRow.ToggleExpandedCommand.Execute(null);
        Assert.True(browserRow.IsExpanded);

        // Emit second tick where service exits and overtakes browser; verify same row instance is reused and IsExpanded sticks.
        harness.ProcessMonitor.EmitExited(200, 0, "svchost.exe");
        harness.CaptureSource.Emit(200, 500_000, TrafficDirection.Inbound, "192.168.1.50", "13.107.4.50");
        harness.Controller.AdvanceOneSecond();

        Assert.Same(serviceRow, harness.ViewModel.Apps[0]);
        Assert.Same(browserRow, harness.ViewModel.Apps[1]);
        Assert.True(browserRow.IsExpanded);
        Assert.True(serviceRow.AllProcessesExited);
    }

    [Fact]
    public void SearchAndSort_FilterRowsAndReorderCorrectly()
    {
        var wifi = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, true, true, "Hotspot", MeteredStatus.Metered, "192.168.1.50");
        using var harness = new TestHarness([wifi]);

        harness.MetadataResolver.Register(1, @"C:\Apps\Alpha.exe", "Alpha App");
        harness.MetadataResolver.Register(2, @"C:\Apps\Beta.exe", "Beta App");
        harness.MetadataResolver.Register(3, @"C:\Windows\System32\svchost.exe", "Delivery Optimization (DoSvc)", isService: true, ["Delivery Optimization (DoSvc)"]);

        harness.ViewModel.StartSessionCommand.Execute(null);
        harness.CaptureSource.Emit(1, 500_000, TrafficDirection.Inbound, "192.168.1.50", "1.1.1.1");
        harness.CaptureSource.Emit(2, 100_000, TrafficDirection.Inbound, "192.168.1.50", "1.1.1.1");
        harness.CaptureSource.Emit(3, 200_000, TrafficDirection.Outbound, "192.168.1.50", "1.1.1.1");
        harness.Controller.AdvanceOneSecond();

        // Sort by UploadBytes puts DoSvc first.
        harness.ViewModel.SelectedSortMode = LiveAppSortMode.UploadBytes;
        Assert.Equal("Delivery Optimization (DoSvc)", harness.ViewModel.Apps[0].DisplayName);

        // Sort by Name puts Alpha first.
        harness.ViewModel.SelectedSortMode = LiveAppSortMode.Name;
        Assert.Equal("Alpha App", harness.ViewModel.Apps[0].DisplayName);

        // Search by service name filters down to DoSvc.
        harness.ViewModel.SearchText = "DoSvc";
        Assert.Single(harness.ViewModel.Apps);
        Assert.Equal("Delivery Optimization (DoSvc)", harness.ViewModel.Apps[0].DisplayName);

        harness.ViewModel.SearchText = string.Empty;
        Assert.Equal(3, harness.ViewModel.Apps.Count);
    }

    [Fact]
    public void StartSession_WhenEtwThrowsUnauthorized_ShowsActionableErrorAndAllowsRetry()
    {
        var wifi = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, true, true, "Hotspot", MeteredStatus.Metered, "192.168.1.50");
        using var harness = new TestHarness([wifi]);

        harness.CaptureSource.StartException = new UnauthorizedAccessException("Access denied (0x80070005)");
        harness.ViewModel.StartSessionCommand.Execute(null);

        Assert.True(harness.ViewModel.HasError);
        Assert.Contains("Elevation", harness.ViewModel.ErrorBannerTitle);
        Assert.Contains("0x80070005", harness.ViewModel.ErrorBannerMessage);
        Assert.Equal(SessionState.Idle, harness.ViewModel.SessionState);
        Assert.True(harness.ViewModel.CanStart);

        // Clear error and retry cleanly.
        harness.CaptureSource.StartException = null;
        harness.ViewModel.StartSessionCommand.Execute(null);

        Assert.False(harness.ViewModel.HasError);
        Assert.Equal(SessionState.Running, harness.ViewModel.SessionState);
    }

    [Fact]
    public void StartSession_ResetsPreviousTimelineAndRaisesResetEvent()
    {
        var wifi = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, true, true, "Hotspot", MeteredStatus.Metered, "192.168.1.50");
        using var harness = new TestHarness([wifi]);

        var resetCount = 0;
        harness.ViewModel.TimelineResetRequested += () => resetCount++;

        harness.ViewModel.StartSessionCommand.Execute(null);
        harness.Controller.AdvanceOneSecond();
        harness.ViewModel.StopSessionCommand.Execute(null);

        // Stop flushes a final snapshot tick, so timeline contains tick 1 + final tick 2.
        Assert.Equal(2, harness.ViewModel.TimelineHistory.Count);

        harness.ViewModel.StartSessionCommand.Execute(null);
        Assert.Empty(harness.ViewModel.TimelineHistory);
        Assert.True(resetCount >= 2);
    }

    private static AdapterInfo MakeAdapter(
        string id,
        string name,
        AdapterKind kind,
        bool isUp,
        bool isPhysicalInternet,
        string? ssid,
        MeteredStatus metered,
        string ip)
    {
        return new AdapterInfo(
            id,
            name,
            name,
            kind,
            isUp,
            isPhysicalInternet,
            ssid,
            metered,
            [IpAddressKey.FromIPAddress(IPAddress.Parse(ip))]);
    }

    private sealed class TestHarness : IDisposable
    {
        public TestHarness(IReadOnlyList<AdapterInfo> adapters)
        {
            Clock = new FakeClock();
            CaptureSource = new FakeCaptureSource();
            ProcessMonitor = new FakeProcessMonitor();
            AdapterMonitor = new FakeAdapterMonitor(adapters);
            MetadataResolver = new FakeMetadataResolver();
            SettingsLauncher = new FakeSettingsLauncher();

            var filter = new TrafficFilter();
            var aggregator = new SessionAggregator(filter, MetadataResolver, Clock);
            Controller = new SessionController(CaptureSource, aggregator, ProcessMonitor, useInternalTimer: false);
            ViewModel = new LiveSessionViewModel(
                Controller,
                filter,
                AdapterMonitor,
                new ImmediateUiDispatcher(),
                SettingsLauncher,
                new NullAppIconProvider());
        }

        public FakeClock Clock { get; }
        public FakeCaptureSource CaptureSource { get; }
        public FakeProcessMonitor ProcessMonitor { get; }
        public FakeAdapterMonitor AdapterMonitor { get; }
        public FakeMetadataResolver MetadataResolver { get; }
        public FakeSettingsLauncher SettingsLauncher { get; }
        public SessionController Controller { get; }
        public LiveSessionViewModel ViewModel { get; }

        public void Dispose()
        {
            ViewModel.Dispose();
            Controller.Dispose();
            AdapterMonitor.Dispose();
        }
    }

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        public long TimestampTicks => UtcNow.UtcTicks;
    }

    private sealed class ImmediateUiDispatcher : IUiDispatcher
    {
        public void Invoke(Action action) => action();
    }

    private sealed class FakeSettingsLauncher : ISystemSettingsLauncher
    {
        public string? LastUri { get; private set; }
        public void OpenUri(string uri) => LastUri = uri;
    }

    private sealed class NullAppIconProvider : IAppIconProvider
    {
        public ImageSource? GetIcon(string executablePath) => null;
    }

    private sealed class FakeAdapterMonitor(IReadOnlyList<AdapterInfo> initial) : IAdapterMonitor
    {
        public event Action<IReadOnlyList<AdapterInfo>>? AdaptersChanged;
        public IReadOnlyList<AdapterInfo> CurrentAdapters { get; private set; } = initial;

        public IReadOnlyList<AdapterInfo> Refresh()
        {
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

    private sealed class FakeCaptureSource : INetworkCaptureSource
    {
        public event Action<TrafficEvent>? TrafficReceived;
        public long DroppedEventCount { get; set; }
        public bool IsRunning { get; private set; }
        public Exception? StartException { get; set; }

        public void Start()
        {
            if (StartException is not null)
            {
                throw StartException;
            }

            IsRunning = true;
        }

        public void Stop() => IsRunning = false;

        public void Emit(int pid, int bytes, TrafficDirection direction, string localIp, string remoteIp)
        {
            TrafficReceived?.Invoke(new TrafficEvent(
                DateTimeOffset.UtcNow.UtcTicks,
                pid,
                TransportProtocol.Tcp,
                direction,
                bytes,
                IpAddressKey.FromIPAddress(IPAddress.Parse(localIp)),
                50000,
                IpAddressKey.FromIPAddress(IPAddress.Parse(remoteIp)),
                443));
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeProcessMonitor : IProcessMonitor
    {
        public event Action<ProcessLifecycleEvent>? ProcessEventReceived;
        public void Start() { }
        public void Stop() { }
        public void EmitExited(int pid, long startTicks, string imageName)
            => ProcessEventReceived?.Invoke(new ProcessLifecycleEvent(pid, startTicks, imageName, true));
        public void Dispose() { }
    }

    private sealed class FakeMetadataResolver : IProcessMetadataResolver
    {
        private readonly Dictionary<int, ProcessMetadata> _entries = [];

        public void Register(int pid, string exePath, string displayName, bool isService = false, IReadOnlyList<string>? services = null)
        {
            var processName = System.IO.Path.GetFileNameWithoutExtension(exePath);
            _entries[pid] = new ProcessMetadata(pid, 0, exePath, processName, displayName, isService, services ?? []);
        }

        public ProcessMetadata Resolve(int processId, long startTimeTicks, string? fallbackImageName = null)
        {
            if (_entries.TryGetValue(processId, out var meta))
            {
                return meta;
            }

            return new ProcessMetadata(processId, startTimeTicks, fallbackImageName ?? string.Empty, $"PID {processId}", $"PID {processId}", false, []);
        }

        public void Evict(int processId) => _entries.Remove(processId);
    }
}
