using System.Net;
using DataMeter.App.Services;
using DataMeter.App.Tray;
using DataMeter.App.ViewModels;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;
using DataMeter.Core.Watchdog;
using DataMeter.Tests.TestDoubles;

namespace DataMeter.Tests;

public sealed class GamingModeIntegrationTests
{
    private static readonly IpAddressKey LocalIp = IpAddressKey.FromIPAddress(IPAddress.Parse("192.168.43.10"));
    private static readonly IpAddressKey RemoteIp = IpAddressKey.FromIPAddress(IPAddress.Parse("151.101.1.140"));

    [Fact]
    public void GamingMode_SuppressesUiRedraws_WhileWatchdogAlertsAndStorageContinue_ThenHydratesOnExit()
    {
        var clock = new StubClock();
        var adapter = new AdapterInfo(
            "wifi-1",
            "Wi-Fi",
            "Wireless",
            AdapterKind.Wifi,
            IsUp: true,
            IsPhysicalInternet: true,
            Ssid: "PhoneHotspot",
            MeteredStatus.Metered,
            [LocalIp]);
        using var adapterMonitor = new FakeAdapterMonitor([adapter]);
        var filter = new TrafficFilter();
        filter.UpdateAdapters([adapter]);

        var metadataResolver = new FakeMetadataResolver();
        metadataResolver.Register(new ProcessMetadata(400, 100, @"C:\Games\Steam\steam.exe", "steam.exe", "Steam", false, []));

        var aggregator = new SessionAggregator(filter, metadataResolver, clock);
        using var capture = new FakeCaptureSource();
        using var controller = new SessionController(capture, aggregator, useInternalTimer: false);
        var repository = new FakeSessionRepository();
        var dispatcherSpy = new CountingUiDispatcher();
        var toastSpy = new ToastNotifierSpy();
        var chimeSpy = new AudioChimeSpy();
        var alertNotifier = new AlertNotifier(toastSpy, chimeSpy);
        var gamingMode = new GamingModeController();
        var watchdog = new WatchdogEvaluator(new WatchdogOptions(
            EnableBackgroundSpike: true,
            BackgroundSpikeBytes: 10_000,
            BackgroundSpikeWindowSeconds: 60,
            BackgroundSpikeCooldownSeconds: 180,
            EnableSessionBudget: false,
            EnableBackgroundUpload: false));

        using var viewModel = new LiveSessionViewModel(
            controller,
            filter,
            adapterMonitor,
            dispatcherSpy,
            new SettingsLauncherSpy(),
            new DummyAppIconProvider(),
            repository,
            clock: clock,
            watchdogEvaluator: watchdog,
            alertNotifier: alertNotifier,
            gamingModeController: gamingMode);

        var pointAddedCount = 0;
        var hydrateCount = 0;
        IReadOnlyList<TimelinePoint>? hydratedPoints = null;
        viewModel.TimelinePointAdded += _ => pointAddedCount++;
        viewModel.TimelineHydrateRequested += points =>
        {
            hydrateCount++;
            hydratedPoints = [.. points];
        };

        // Start session and emit 2 visible ticks.
        viewModel.StartSessionCommand.Execute(null);
        EmitTick(capture, controller, clock, byteCount: 1_000);
        EmitTick(capture, controller, clock, byteCount: 1_000);

        Assert.Equal(2, pointAddedCount);
        Assert.Equal(0, hydrateCount);
        Assert.Equal(0, viewModel.SuppressedUiTickCount);

        // Engage Gaming Mode and emit 5 ticks crossing the 10 KB background spike threshold.
        gamingMode.EnterGamingMode();
        dispatcherSpy.Reset();

        EmitTick(capture, controller, clock, byteCount: 2_000);
        EmitTick(capture, controller, clock, byteCount: 2_000);
        EmitTick(capture, controller, clock, byteCount: 2_000);
        EmitTick(capture, controller, clock, byteCount: 2_000);
        EmitTick(capture, controller, clock, byteCount: 2_000);

        // Zero UI dispatcher calls and zero live chart point additions while hidden.
        Assert.Equal(0, dispatcherSpy.InvokeCount);
        Assert.Equal(2, pointAddedCount);
        Assert.Equal(5, viewModel.SuppressedUiTickCount);

        // Watchdog still alerted immediately in the background.
        var toast = Assert.Single(toastSpy.Toasts);
        Assert.Equal("Background Spike: Steam", toast.Title);
        Assert.True(toast.IsWarning);
        Assert.Equal(1, chimeSpy.PlayCount);

        // Exit Gaming Mode -> single batch hydration pass restores timeline, totals, and alerts.
        gamingMode.ExitGamingMode();

        Assert.Equal(1, hydrateCount);
        Assert.NotNull(hydratedPoints);
        Assert.Equal(7, hydratedPoints.Count);
        Assert.Equal("00:07", viewModel.ElapsedText);
        Assert.Equal("12.0 KB", viewModel.TotalBytesText);
        Assert.Equal(1, viewModel.AlertCount);
        Assert.True(viewModel.HasActiveAlertBanner);
        Assert.Single(viewModel.Alerts);
        Assert.Equal("BG Spike", viewModel.Alerts[0].RuleBadge);

        // Stopping saves the alert in the final SessionReport.
        SessionReport? completedReport = null;
        viewModel.SessionReportReady += r => completedReport = r;
        viewModel.StopSessionCommand.Execute(null);

        Assert.NotNull(completedReport);
        var reportAlert = Assert.Single(completedReport.Alerts);
        Assert.Equal("background_spike", reportAlert.RuleType);
        Assert.Equal(10_000, reportAlert.TriggerBytes);
    }

    private static void EmitTick(FakeCaptureSource capture, SessionController controller, StubClock clock, int byteCount)
    {
        clock.Advance(TimeSpan.FromSeconds(1));
        capture.Emit(clock.TimestampTicks, 400, TransportProtocol.Tcp, TrafficDirection.Inbound, byteCount, LocalIp, RemoteIp);
        controller.AdvanceOneSecond();
    }

    private sealed class CountingUiDispatcher : IUiDispatcher
    {
        public int InvokeCount { get; private set; }

        public void Invoke(Action action)
        {
            InvokeCount++;
            action();
        }

        public void Reset() => InvokeCount = 0;
    }

    private sealed class ToastNotifierSpy : IToastNotifier
    {
        public List<(string Title, string Message, bool IsWarning)> Toasts { get; } = [];

        public void ShowToast(string title, string message, bool isWarning) =>
            Toasts.Add((title, message, isWarning));
    }

    private sealed class AudioChimeSpy : IAudioChimePlayer
    {
        public int PlayCount { get; private set; }

        public void PlayAlertChime() => PlayCount++;
    }
}
