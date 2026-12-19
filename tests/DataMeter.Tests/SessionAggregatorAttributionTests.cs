using System.Net;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class SessionAggregatorAttributionTests
{
    [Fact]
    public void FlushSecondTick_MatchesMultiProcessForegroundByAppKeyAndResolvesDomains()
    {
        var clock = new FakeClock();
        var filter = new TrafficFilter();
        var adapter = new AdapterInfo(
            "wifi-1",
            "Wi-Fi",
            "Intel Wi-Fi 6",
            AdapterKind.Wifi,
            true,
            true,
            "PhoneHotspot",
            MeteredStatus.Metered,
            [IpAddressKey.FromIPAddress(IPAddress.Parse("192.168.43.10"))]);
        filter.UpdateAdapters([adapter]);

        var dnsCache = new DnsCorrelationCache(clock);
        var redditIp = IpAddressKey.FromIPAddress(IPAddress.Parse("151.101.65.140"));
        var dohIp = IpAddressKey.FromIPAddress(IPAddress.Parse("172.64.155.10"));
        dnsCache.Record(new DnsRecord(1002, "v.redd.it", [redditIp], clock.UtcNow.UtcTicks));

        var foreground = new FakeWindowMonitor
        {
            // UI PID is 1001; network child PID is 1002 — both share the same exe/AppKey.
            Current = new WindowSample(1001, "r/pathofexile2 - Reddit - Thorium", "r/pathofexile2 - Reddit", clock.UtcNow.UtcTicks),
        };

        var metadata = new FakeMetadataResolver(new Dictionary<int, ProcessMetadata>
        {
            [1001] = new(1001, 0, @"C:\Apps\Thorium\thorium.exe", "thorium", "Thorium Browser", false, []),
            [1002] = new(1002, 0, @"C:\Apps\Thorium\thorium.exe", "thorium", "Thorium Browser", false, []),
            [2001] = new(2001, 0, @"C:\Apps\Steam\steam.exe", "steam", "Steam", false, []),
        });

        var aggregator = new SessionAggregator(filter, metadata, clock, dnsCache, foreground);
        aggregator.SetAcceptingTraffic(true);

        var localIp = adapter.LocalAddresses[0];
        aggregator.RecordTraffic(new TrafficEvent(1, 1002, TransportProtocol.Tcp, TrafficDirection.Inbound, 500_000, localIp, 50000, redditIp, 443));
        aggregator.RecordTraffic(new TrafficEvent(2, 1002, TransportProtocol.Tcp, TrafficDirection.Inbound, 200_000, localIp, 50001, dohIp, 443));
        aggregator.RecordTraffic(new TrafficEvent(3, 2001, TransportProtocol.Tcp, TrafficDirection.Inbound, 300_000, localIp, 50002, dohIp, 443));

        var tick = aggregator.FlushSecondTick();

        Assert.Equal("exe:c:\\apps\\thorium\\thorium.exe", tick.ForegroundAppKey);
        Assert.Equal("r/pathofexile2 - Reddit", tick.ForegroundWindowTitle);
        Assert.NotNull(tick.AppSamples);
        Assert.Equal(2, tick.AppSamples.Count);

        var thorium = tick.Apps.Single(a => a.DisplayName == "Thorium Browser");
        Assert.Equal(700_000, thorium.ForegroundBytes);
        Assert.Equal(0, thorium.BackgroundBytes);
        Assert.Equal(2, thorium.Domains.Count);
        Assert.Equal("v.redd.it", thorium.Domains[0].Domain);
        Assert.Equal(500_000, thorium.Domains[0].RxBytes);
        Assert.Equal(DomainNormalizer.UnresolvedDomainKey, thorium.Domains[1].Domain);
        Assert.Equal(200_000, thorium.Domains[1].RxBytes);

        var steam = tick.Apps.Single(a => a.DisplayName == "Steam");
        Assert.Equal(0, steam.ForegroundBytes);
        Assert.Equal(300_000, steam.BackgroundBytes);
    }

    [Fact]
    public void SessionController_WarmStartsDnsCacheAndRoutesLiveDnsRecords()
    {
        var clock = new FakeClock();
        var filter = new TrafficFilter();
        var adapter = new AdapterInfo(
            "usb-1",
            "USB Tether",
            "Android RNDIS",
            AdapterKind.UsbTethering,
            true,
            true,
            null,
            MeteredStatus.Metered,
            [IpAddressKey.FromIPAddress(IPAddress.Parse("192.168.42.129"))]);
        filter.UpdateAdapters([adapter]);

        var dnsCache = new DnsCorrelationCache(clock);
        var warmIp = IpAddressKey.FromIPAddress(IPAddress.Parse("162.159.135.42"));
        var liveIp = IpAddressKey.FromIPAddress(IPAddress.Parse("162.159.136.42"));

        var warmStarter = new FakeWarmStarter([new DnsRecord(0, "discord.media", [warmIp], clock.UtcNow.UtcTicks)]);
        var dnsMonitor = new FakeDnsMonitor();
        var capture = new FakeCaptureSource();
        var metadata = new FakeMetadataResolver(new Dictionary<int, ProcessMetadata>());
        var aggregator = new SessionAggregator(filter, metadata, clock, dnsCache);

        using var controller = new SessionController(
            capture,
            aggregator,
            useInternalTimer: false,
            dnsMonitor: dnsMonitor,
            dnsCacheWarmStarter: warmStarter,
            dnsCache: dnsCache);

        controller.Start();

        Assert.True(dnsMonitor.IsRunning);
        Assert.True(dnsCache.TryResolve(0, warmIp, out var warmDomain));
        Assert.Equal("discord.media", warmDomain);

        dnsMonitor.Emit(new DnsRecord(55, "steamcontent.com", [liveIp], clock.UtcNow.UtcTicks));
        Assert.True(dnsCache.TryResolve(55, liveIp, out var liveDomain));
        Assert.Equal("steamcontent.com", liveDomain);

        controller.Stop();
        Assert.False(dnsMonitor.IsRunning);
    }

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        public long TimestampTicks => UtcNow.UtcTicks;
    }

    private sealed class FakeWindowMonitor : IWindowTitleMonitor
    {
        public WindowSample? Current { get; set; }
        public WindowSample? GetForegroundWindow() => Current;
    }

    private sealed class FakeMetadataResolver(Dictionary<int, ProcessMetadata> map) : IProcessMetadataResolver
    {
        public ProcessMetadata Resolve(int processId, long startTimeTicks, string? fallbackImageName)
        {
            return map.TryGetValue(processId, out var meta)
                ? meta
                : new ProcessMetadata(processId, startTimeTicks, string.Empty, fallbackImageName ?? $"PID {processId}", fallbackImageName ?? $"PID {processId}", false, []);
        }

        public void Evict(int processId)
        {
        }
    }

    private sealed class FakeWarmStarter(IReadOnlyList<DnsRecord> records) : IDnsCacheWarmStarter
    {
        public IReadOnlyList<DnsRecord> ReadLocalCache() => records;
    }

    private sealed class FakeDnsMonitor : IDnsMonitor
    {
        public bool IsRunning { get; private set; }
        public event Action<DnsRecord>? DnsRecordReceived;
        public void Start() => IsRunning = true;
        public void Stop() => IsRunning = false;
        public void Emit(DnsRecord record) => DnsRecordReceived?.Invoke(record);
        public void Dispose() => Stop();
    }

    private sealed class FakeCaptureSource : INetworkCaptureSource
    {
        public bool IsRunning { get; private set; }
        public long DroppedEventCount => 0;
        public event Action<TrafficEvent>? TrafficReceived { add { } remove { } }
        public void Start() => IsRunning = true;
        public void Stop() => IsRunning = false;
        public void Dispose() => Stop();
    }
}
