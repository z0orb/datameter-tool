using System.Diagnostics;
using System.IO;
using System.Net;
using DataMeter.App.ViewModels;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;
using DataMeter.Storage;
using DataMeter.Tests.TestDoubles;
using Xunit.Abstractions;

namespace DataMeter.Tests;

public sealed class PerformanceAndHardeningTests : IDisposable
{
    private static readonly IpAddressKey WifiIp1 = Ip("192.168.43.10");
    private static readonly IpAddressKey WifiIp2 = Ip("192.168.43.77");
    private static readonly IpAddressKey UsbIp = Ip("192.168.42.50");
    private static readonly IpAddressKey RemoteIpA = Ip("151.101.1.140");
    private static readonly IpAddressKey RemoteIpB = Ip("104.16.132.229");

    private readonly ITestOutputHelper _output;
    private readonly string _tempDir;

    public PerformanceAndHardeningTests(ITestOutputHelper output)
    {
        _output = output;
        _tempDir = Path.Combine(Path.GetTempPath(), $"datameter-p7-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SessionAggregator_HighThroughputBurst_ConservesExactBytesAcrossConcurrentProducers()
    {
        const int producerCount = 16;
        const int eventsPerProducer = 12_500;
        const int bytesPerEvent = 1_024;
        const long expectedTotalBytes = (long)producerCount * eventsPerProducer * bytesPerEvent;
        const long expectedHalfBytes = expectedTotalBytes / 2;

        var adapter = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, isUp: true, isPhysical: true, "Hotspot", MeteredStatus.Metered, WifiIp1);
        var filter = new TrafficFilter();
        filter.UpdateAdapters([adapter]);
        var resolver = new FakeMetadataResolver();
        RegisterBurstApps(resolver, producerCount);
        var clock = new StubClock();
        var aggregator = new SessionAggregator(filter, resolver, clock);
        aggregator.SetState(SessionState.Running);
        aggregator.SetAcceptingTraffic(true);

        var stopwatch = Stopwatch.StartNew();
        EmitConcurrentBurst(aggregator, producerCount, eventsPerProducer, bytesPerEvent);
        var snapshot = aggregator.FlushSecondTick();
        stopwatch.Stop();

        _output.WriteLine($"Burst: {producerCount * eventsPerProducer:N0} events in {stopwatch.ElapsedMilliseconds} ms (0 lost)");

        Assert.Equal(producerCount, snapshot.Apps.Count);
        Assert.Equal(expectedHalfBytes, snapshot.TickRxBytes);
        Assert.Equal(expectedHalfBytes, snapshot.TickTxBytes);
        Assert.Equal(expectedHalfBytes, snapshot.CumulativeRxBytes);
        Assert.Equal(expectedHalfBytes, snapshot.CumulativeTxBytes);
        Assert.Equal(expectedTotalBytes, snapshot.Apps.Sum(a => a.TotalBytes));
    }

    [Fact]
    public void SessionAggregator_ExitedPidPruning_RetainsExitedAppSummaryAndHandlesReuseAfterGracePeriod()
    {
        const int reusedPid = 700;
        var adapter = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, isUp: true, isPhysical: true, "Hotspot", MeteredStatus.Metered, WifiIp1);
        var filter = new TrafficFilter();
        filter.UpdateAdapters([adapter]);
        var resolver = new FakeMetadataResolver();
        resolver.Register(reusedPid, @"C:\Apps\updater.exe", "Updater", startTimeTicks: 100);
        var clock = new StubClock();
        var aggregator = new SessionAggregator(filter, resolver, clock);
        aggregator.SetState(SessionState.Running);
        aggregator.SetAcceptingTraffic(true);

        aggregator.RecordProcessEvent(new ProcessLifecycleEvent(reusedPid, 100, @"C:\Apps\updater.exe", IsExited: false));
        aggregator.RecordTraffic(MakeEvent(clock.TimestampTicks, reusedPid, TransportProtocol.Tcp, TrafficDirection.Inbound, 4_000, WifiIp1, RemoteIpA));
        aggregator.RecordProcessEvent(new ProcessLifecycleEvent(reusedPid, 100, @"C:\Apps\updater.exe", IsExited: true));
        AdvanceAggregatorTicks(aggregator, clock, 7);

        resolver.Register(reusedPid, @"C:\Apps\game.exe", "Game", startTimeTicks: 200);
        aggregator.RecordProcessEvent(new ProcessLifecycleEvent(reusedPid, 200, @"C:\Apps\game.exe", IsExited: false));
        aggregator.RecordTraffic(MakeEvent(clock.TimestampTicks, reusedPid, TransportProtocol.Udp, TrafficDirection.Inbound, 9_000, WifiIp1, RemoteIpB));
        var finalTick = aggregator.FlushSecondTick();

        Assert.Equal(2, finalTick.Apps.Count);
        Assert.Equal("Game", finalTick.Apps[0].DisplayName);
        Assert.Equal(9_000, finalTick.Apps[0].RxBytes);
        Assert.False(finalTick.Apps[0].AllProcessesExited);
        Assert.Equal("Updater", finalTick.Apps[1].DisplayName);
        Assert.Equal(4_000, finalTick.Apps[1].RxBytes);
        Assert.True(finalTick.Apps[1].AllProcessesExited);
    }

    [Fact]
    public void SessionAggregator_CachedDomainSummaries_InvalidateImmediatelyOnNewDomainTraffic()
    {
        var adapter = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, isUp: true, isPhysical: true, "Hotspot", MeteredStatus.Metered, WifiIp1);
        var filter = new TrafficFilter();
        filter.UpdateAdapters([adapter]);
        var resolver = new FakeMetadataResolver();
        resolver.Register(100, @"C:\Apps\thorium.exe", "Thorium Browser");
        var clock = new StubClock();
        var dnsCache = new DnsCorrelationCache(clock);
        dnsCache.Record(new DnsRecord(100, "v.redd.it", [RemoteIpA], clock.TimestampTicks));
        dnsCache.Record(new DnsRecord(100, "i.redd.it", [RemoteIpB], clock.TimestampTicks));
        var aggregator = new SessionAggregator(filter, resolver, clock, dnsCache);
        aggregator.SetState(SessionState.Running);
        aggregator.SetAcceptingTraffic(true);

        aggregator.RecordTraffic(MakeEvent(clock.TimestampTicks, 100, TransportProtocol.Tcp, TrafficDirection.Inbound, 2_000, WifiIp1, RemoteIpA));
        var tick1 = aggregator.FlushSecondTick();
        var idleTick = aggregator.FlushSecondTick();

        aggregator.RecordTraffic(MakeEvent(clock.TimestampTicks, 100, TransportProtocol.Tcp, TrafficDirection.Inbound, 5_000, WifiIp1, RemoteIpB));
        var tick3 = aggregator.FlushSecondTick();

        var domain1 = Assert.Single(tick1.Apps[0].Domains);
        Assert.Equal("v.redd.it", domain1.Domain);
        Assert.Equal(2_000, domain1.RxBytes);

        var idleDomain = Assert.Single(idleTick.Apps[0].Domains);
        Assert.Equal("v.redd.it", idleDomain.Domain);
        Assert.Equal(2_000, idleDomain.RxBytes);

        Assert.Equal(2, tick3.Apps[0].Domains.Count);
        Assert.Equal("i.redd.it", tick3.Apps[0].Domains[0].Domain);
        Assert.Equal(5_000, tick3.Apps[0].Domains[0].RxBytes);
        Assert.Equal("v.redd.it", tick3.Apps[0].Domains[1].Domain);
        Assert.Equal(2_000, tick3.Apps[0].Domains[1].RxBytes);
    }

    [Fact]
    public void SessionStorageWriter_AbortSession_DeletesOrphanedSessionFromRepository()
    {
        var repository = CreateInitializedRepository("abort.db");
        var clock = new StubClock();
        using var writer = new SessionStorageWriter(repository);

        writer.BeginSession(CreateSessionMetadata(clock.UtcNow));
        writer.AbortSession();

        Assert.Null(writer.ActiveSessionId);
        Assert.Empty(repository.ListSessions());
        Assert.Empty(repository.RecoverInterruptedSessions(clock.UtcNow.AddMinutes(1)));
    }

    [Fact]
    public void LiveSessionViewModel_FailedStart_AbortsOrphanedSqliteSession()
    {
        var repository = CreateInitializedRepository("failed-start.db");
        var clock = new StubClock();
        var adapter = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, isUp: true, isPhysical: true, "Hotspot", MeteredStatus.Metered, WifiIp1);
        using var adapterMonitor = new FakeAdapterMonitor([adapter]);
        var filter = new TrafficFilter();
        filter.UpdateAdapters([adapter]);
        using var capture = new FakeCaptureSource { StartException = new UnauthorizedAccessException("Access denied") };
        using var controller = new SessionController(capture, new SessionAggregator(filter, new FakeMetadataResolver(), clock), useInternalTimer: false);
        using var viewModel = new LiveSessionViewModel(
            controller,
            filter,
            adapterMonitor,
            new ImmediateUiDispatcher(),
            new SettingsLauncherSpy(),
            new DummyAppIconProvider(),
            repository,
            clock: clock);

        viewModel.StartSessionCommand.Execute(null);

        Assert.True(viewModel.HasError);
        Assert.Equal("Administrator Elevation Required", viewModel.ErrorBannerTitle);
        Assert.Equal(SessionState.Idle, viewModel.SessionState);
        Assert.Empty(repository.ListSessions());
    }

    [Fact]
    public void SessionStorageWriter_WithoutRepository_CompactsHistoricalTicksWhilePreservingFinalAppsAndClassification()
    {
        var clock = new StubClock();
        using var writer = new SessionStorageWriter(repository: null);
        writer.BeginSession(CreateSessionMetadata(clock.UtcNow));

        FeedInMemoryTicks(writer, clock, count: 20);
        var report = writer.CompleteSession(clock.UtcNow);

        Assert.Equal(20, report.Session.ActiveSeconds);
        Assert.Equal(20, report.Timeline.Count);
        Assert.Equal(2, report.Apps.Count);
        Assert.Equal(4_000_000, report.Apps[0].RxBytes);
        Assert.Equal(200_000, report.Apps[1].RxBytes);
        Assert.NotEmpty(report.TopActions);
    }

    [Fact]
    public void LongSoakIntegration_OneSimulatedHour_MaintainsExactTotalsAndCleanWalCheckpoint()
    {
        const int totalSeconds = 3_600;
        const int appCount = 10;
        const long rxPerAppPerSecond = 2_000;
        const long txPerAppPerSecond = 500;
        const long expectedRx = (long)totalSeconds * appCount * rxPerAppPerSecond;
        const long expectedTx = (long)totalSeconds * appCount * txPerAppPerSecond;

        var dbPath = Path.Combine(_tempDir, "soak.db");
        var factory = new SqliteConnectionFactory(dbPath);
        var repository = new SessionRepository(factory);
        repository.Initialize();

        var adapter = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, isUp: true, isPhysical: true, "Hotspot", MeteredStatus.Metered, WifiIp1);
        var filter = new TrafficFilter();
        filter.UpdateAdapters([adapter]);
        var resolver = new FakeMetadataResolver();
        RegisterSoakApps(resolver, appCount);
        var clock = new StubClock();
        var aggregator = new SessionAggregator(filter, resolver, clock);
        aggregator.SetState(SessionState.Running);
        aggregator.SetAcceptingTraffic(true);

        using var writer = new SessionStorageWriter(repository, batchSize: SessionStorageWriter.DefaultBatchSize);
        writer.BeginSession(CreateSessionMetadata(clock.UtcNow));

        var heapBefore = GC.GetTotalMemory(forceFullCollection: true);
        var stopwatch = Stopwatch.StartNew();

        RunSimulatedSoak(aggregator, writer, clock, totalSeconds, appCount, rxPerAppPerSecond, txPerAppPerSecond);
        var report = writer.CompleteSession(clock.UtcNow);

        stopwatch.Stop();
        var heapAfter = GC.GetTotalMemory(forceFullCollection: true);
        var heapDeltaBytes = heapAfter - heapBefore;
        var walPath = dbPath + "-wal";
        var walSizeBytes = File.Exists(walPath) ? new FileInfo(walPath).Length : 0;
        var dbSizeBytes = new FileInfo(dbPath).Length;

        _output.WriteLine(
            $"1h soak: {stopwatch.ElapsedMilliseconds} ms wall, heap delta {heapDeltaBytes / 1024.0:F1} KB, DB {dbSizeBytes / 1024.0:F1} KB, WAL {walSizeBytes} B");

        Assert.Equal(SessionStatus.Completed, report.Session.Status);
        Assert.Equal(totalSeconds, report.Session.ActiveSeconds);
        Assert.Equal(expectedRx, report.Session.TotalRxBytes);
        Assert.Equal(expectedTx, report.Session.TotalTxBytes);
        Assert.Equal(totalSeconds, report.Timeline.Count);
        Assert.Equal(appCount, report.Apps.Count);
        Assert.Equal(0, walSizeBytes);
        Assert.True(heapDeltaBytes < 20_000_000, $"Expected retained heap delta < 20 MB, got {heapDeltaBytes} bytes.");
    }

    [Fact]
    public void HotspotDisconnectReconnect_AdapterIpChangeMidSession_ResumesCountingWithoutLoss()
    {
        var wifiBefore = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, isUp: true, isPhysical: true, "PhoneHotspot", MeteredStatus.Metered, WifiIp1);
        var wifiAfter = MakeAdapter("wifi-1", "Wi-Fi", AdapterKind.Wifi, isUp: true, isPhysical: true, "PhoneHotspot", MeteredStatus.Metered, WifiIp2);
        var usbTether = MakeAdapter("usb-1", "Ethernet 2", AdapterKind.UsbTethering, isUp: true, isPhysical: true, null, MeteredStatus.Metered, UsbIp);

        var clock = new StubClock();
        using var adapterMonitor = new FakeAdapterMonitor([wifiBefore]);
        var filter = new TrafficFilter();
        var resolver = new FakeMetadataResolver();
        resolver.Register(100, @"C:\Apps\game.exe", "Online Game");
        var aggregator = new SessionAggregator(filter, resolver, clock);
        using var capture = new FakeCaptureSource();
        using var controller = new SessionController(capture, aggregator, useInternalTimer: false);
        using var viewModel = new LiveSessionViewModel(
            controller,
            filter,
            adapterMonitor,
            new ImmediateUiDispatcher(),
            new SettingsLauncherSpy(),
            new DummyAppIconProvider(),
            clock: clock);

        SessionReport? completedReport = null;
        viewModel.SessionReportReady += r => completedReport = r;

        // Lock onto Wi-Fi hotspot specifically so unmatched IPs during disconnect are strictly excluded.
        viewModel.SelectedAdapter = viewModel.AdapterOptions.Single(o => o.AdapterId == "wifi-1");
        viewModel.StartSessionCommand.Execute(null);
        capture.Emit(MakeEvent(clock.TimestampTicks, 100, TransportProtocol.Udp, TrafficDirection.Inbound, 3_000, WifiIp1, RemoteIpA));
        controller.AdvanceOneSecond();

        // Simulate hotspot disconnect (adapter still present, IsUp = false, no IP) — stray packets on old IP are dropped.
        var wifiDown = wifiBefore with { IsUp = false, LocalAddresses = [] };
        adapterMonitor.PushAdapters([wifiDown]);
        capture.Emit(MakeEvent(clock.TimestampTicks, 100, TransportProtocol.Udp, TrafficDirection.Inbound, 9_999, WifiIp1, RemoteIpA));
        controller.AdvanceOneSecond();

        // Reconnect Wi-Fi with a renewed DHCP IP (selection preserved automatically).
        adapterMonitor.PushAdapters([wifiAfter]);
        capture.Emit(MakeEvent(clock.TimestampTicks, 100, TransportProtocol.Udp, TrafficDirection.Inbound, 4_000, WifiIp2, RemoteIpA));
        controller.AdvanceOneSecond();

        // Switch to All Internet Adapters and move from Wi-Fi hotspot to USB tethering.
        viewModel.SelectedAdapter = viewModel.AdapterOptions.Single(o => o.Mode == AdapterSelectionMode.AllInternetAdapters);
        adapterMonitor.PushAdapters([usbTether]);
        capture.Emit(MakeEvent(clock.TimestampTicks, 100, TransportProtocol.Udp, TrafficDirection.Inbound, 5_000, UsbIp, RemoteIpA));
        viewModel.StopSessionCommand.Execute(null);

        Assert.NotNull(completedReport);
        Assert.Equal(12_000, completedReport.Session.TotalRxBytes);
        Assert.Equal(0, completedReport.Session.TotalTxBytes);
        Assert.Equal(12_000, completedReport.Apps[0].RxBytes);
    }

    private SessionRepository CreateInitializedRepository(string fileName)
    {
        var dbPath = Path.Combine(_tempDir, fileName);
        var repository = new SessionRepository(new SqliteConnectionFactory(dbPath));
        repository.Initialize();
        return repository;
    }

    private static SessionMetadata CreateSessionMetadata(DateTimeOffset startedAtUtc) =>
        new(startedAtUtc, AdapterSelectionMode.AllInternetAdapters, null, "All Internet Adapters", AdapterKind.Wifi, WasMetered: true);

    private static void RegisterBurstApps(FakeMetadataResolver resolver, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var pid = 1000 + i;
            resolver.Register(pid, $@"C:\Apps\burst{i}.exe", $"Burst App {i}");
        }
    }

    private static void EmitConcurrentBurst(
        SessionAggregator aggregator,
        int producerCount,
        int eventsPerProducer,
        int bytesPerEvent)
    {
        Parallel.For(0, producerCount, producerIndex =>
        {
            var pid = 1000 + producerIndex;
            for (var i = 0; i < eventsPerProducer; i++)
            {
                var direction = (i & 1) == 0 ? TrafficDirection.Inbound : TrafficDirection.Outbound;
                var protocol = (i & 3) == 0 ? TransportProtocol.Udp : TransportProtocol.Tcp;
                aggregator.RecordTraffic(MakeEvent(i, pid, protocol, direction, bytesPerEvent, WifiIp1, RemoteIpA));
            }
        });
    }

    private static void AdvanceAggregatorTicks(SessionAggregator aggregator, StubClock clock, int tickCount)
    {
        for (var i = 0; i < tickCount; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            aggregator.FlushSecondTick();
        }
    }

    private static void FeedInMemoryTicks(SessionStorageWriter writer, StubClock clock, int count)
    {
        for (var sec = 1; sec <= count; sec++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            var rxA = 200_000L;
            var rxB = 10_000L;
            var cumA = rxA * sec;
            var cumB = rxB * sec;

            var apps = new List<AppTrafficSummary>
            {
                new("exe:a", "Downloader", @"C:\Apps\downloader.exe", false, [], cumA, 0, rxA, 0, rxA, 0, cumA, 0, 0, 0, 1, sec, false, [], 0, cumA, []),
                new("exe:b", "Game", @"C:\Apps\game.exe", false, [], cumB, 0, rxB, 0, rxB, 0, 0, 0, cumB, 0, 1, sec, false, [], cumB, 0, []),
            };
            var samples = new List<AppSecondSample>
            {
                new(sec, "exe:a", "Downloader", false, rxA, 0, 0, 0, false, null, []),
                new(sec, "exe:b", "Game", false, 0, 0, rxB, 0, true, "Game", []),
            };

            writer.RecordTick(new SecondTickSnapshot(
                sec,
                clock.UtcNow,
                SessionState.Running,
                rxA + rxB,
                0,
                cumA + cumB,
                0,
                0,
                apps,
                "exe:b",
                "Game",
                samples));
        }
    }

    private static void RegisterSoakApps(FakeMetadataResolver resolver, int appCount)
    {
        for (var i = 0; i < appCount; i++)
        {
            var pid = 2000 + i;
            resolver.Register(pid, $@"C:\Apps\soak{i}.exe", $"Soak App {i}");
        }
    }

    private static void RunSimulatedSoak(
        SessionAggregator aggregator,
        SessionStorageWriter writer,
        StubClock clock,
        int totalSeconds,
        int appCount,
        long rxBytes,
        long txBytes)
    {
        for (var sec = 1; sec <= totalSeconds; sec++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            for (var i = 0; i < appCount; i++)
            {
                var pid = 2000 + i;
                var remote = (i & 1) == 0 ? RemoteIpA : RemoteIpB;
                aggregator.RecordTraffic(MakeEvent(clock.TimestampTicks, pid, TransportProtocol.Tcp, TrafficDirection.Inbound, (int)rxBytes, WifiIp1, remote));
                aggregator.RecordTraffic(MakeEvent(clock.TimestampTicks, pid, TransportProtocol.Tcp, TrafficDirection.Outbound, (int)txBytes, WifiIp1, remote));
            }

            writer.RecordTick(aggregator.FlushSecondTick());
        }
    }

    private static IpAddressKey Ip(string address) => IpAddressKey.FromIPAddress(IPAddress.Parse(address));

    private static TrafficEvent MakeEvent(
        long ticks,
        int pid,
        TransportProtocol protocol,
        TrafficDirection direction,
        int byteCount,
        IpAddressKey localIp,
        IpAddressKey remoteIp) =>
        new(ticks, pid, protocol, direction, byteCount, localIp, 50000, remoteIp, 443);

    private static AdapterInfo MakeAdapter(
        string id,
        string name,
        AdapterKind kind,
        bool isUp,
        bool isPhysical,
        string? ssid,
        MeteredStatus metered,
        IpAddressKey ip) =>
        new(id, name, name, kind, isUp, isPhysical, ssid, metered, [ip]);
}
