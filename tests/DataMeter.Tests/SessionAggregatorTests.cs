using System.Net;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public class SessionAggregatorTests
{
    private static readonly IpAddressKey LocalIp = IpAddressKey.FromIPAddress(IPAddress.Parse("10.126.180.26"));
    private static readonly IpAddressKey RemoteIp = IpAddressKey.FromIPAddress(IPAddress.Parse("1.1.1.1"));

    [Fact]
    public void SessionController_StartPauseResumeStop_FreezesElapsedAndIgnoresPausedTraffic()
    {
        var clock = new FakeClock();
        var capture = new FakeCaptureSource();
        var resolver = new FakeMetadataResolver
        {
            [100] = new ProcessMetadata(100, 10, @"C:\Apps\thorium.exe", "thorium", "Thorium Browser", false, []),
        };
        var filter = new TrafficFilter();
        var aggregator = new SessionAggregator(filter, resolver, clock);
        using var controller = new SessionController(capture, aggregator, useInternalTimer: false);

        controller.Start();
        Assert.Equal(SessionState.Running, controller.State);

        capture.Emit(100, TransportProtocol.Tcp, TrafficDirection.Inbound, 5000);
        var tick1 = controller.AdvanceOneSecond();
        Assert.NotNull(tick1);
        Assert.Equal(1, tick1.SecondOffset);
        Assert.Equal(5000, tick1.CumulativeRxBytes);

        // Pause must discard incoming traffic and prevent elapsed ticks.
        controller.Pause();
        Assert.Equal(SessionState.Paused, controller.State);
        capture.Emit(100, TransportProtocol.Tcp, TrafficDirection.Inbound, 99999);
        Assert.Null(controller.AdvanceOneSecond());

        controller.Resume();
        Assert.Equal(SessionState.Running, controller.State);
        capture.Emit(100, TransportProtocol.Udp, TrafficDirection.Outbound, 2000);
        var tick2 = controller.AdvanceOneSecond();
        Assert.NotNull(tick2);
        Assert.Equal(2, tick2.SecondOffset);
        Assert.Equal(5000, tick2.CumulativeRxBytes);
        Assert.Equal(2000, tick2.CumulativeTxBytes);

        var finalSnapshot = controller.Stop();
        Assert.NotNull(finalSnapshot);
        Assert.Equal(SessionState.Stopped, controller.State);
        Assert.Equal(5000, finalSnapshot.CumulativeRxBytes);
        Assert.Equal(2000, finalSnapshot.CumulativeTxBytes);
        Assert.False(capture.IsRunning);
    }

    [Fact]
    public void Aggregator_RetainsExitedProcessesAndHandlesPidReuse()
    {
        var clock = new FakeClock();
        var resolver = new FakeMetadataResolver
        {
            [500] = new ProcessMetadata(500, 100, @"C:\Apps\updater.exe", "updater", "Updater", false, []),
        };
        var aggregator = new SessionAggregator(new TrafficFilter(), resolver, clock);
        aggregator.SetAcceptingTraffic(true);
        aggregator.SetState(SessionState.Running);

        aggregator.RecordProcessEvent(new ProcessLifecycleEvent(500, 100, @"C:\Apps\updater.exe", IsExited: false));
        aggregator.RecordTraffic(MakeEvent(500, TrafficDirection.Inbound, 4000));
        aggregator.RecordProcessEvent(new ProcessLifecycleEvent(500, 100, @"C:\Apps\updater.exe", IsExited: true));

        var tick1 = aggregator.FlushSecondTick();
        var app1 = Assert.Single(tick1.Apps);
        Assert.True(app1.AllProcessesExited);
        Assert.Equal(4000, app1.RxBytes);

        // PID 500 reused by a completely different process with a new start time.
        resolver[500] = new ProcessMetadata(500, 200, @"C:\Apps\game.exe", "game", "Game", false, []);
        aggregator.RecordProcessEvent(new ProcessLifecycleEvent(500, 200, @"C:\Apps\game.exe", IsExited: false));
        aggregator.RecordTraffic(MakeEvent(500, TrafficDirection.Inbound, 7000));

        var tick2 = aggregator.FlushSecondTick();
        Assert.Equal(2, tick2.Apps.Count);
        Assert.Equal("Game", tick2.Apps[0].DisplayName);
        Assert.Equal(7000, tick2.Apps[0].RxBytes);
        Assert.False(tick2.Apps[0].AllProcessesExited);
        Assert.Equal("Updater", tick2.Apps[1].DisplayName);
        Assert.Equal(4000, tick2.Apps[1].RxBytes);
        Assert.True(tick2.Apps[1].AllProcessesExited);
    }

    [Fact]
    public async Task Aggregator_ConcurrentEventStressTest_ConservesExactByteCount()
    {
        var clock = new FakeClock();
        var resolver = new FakeMetadataResolver();
        var aggregator = new SessionAggregator(new TrafficFilter(), resolver, clock);
        aggregator.SetAcceptingTraffic(true);
        aggregator.SetState(SessionState.Running);

        const int threads = 8;
        const int eventsPerThread = 5000;
        const int bytesPerEvent = 100;

        var tasks = Enumerable.Range(0, threads).Select(t => Task.Run(() =>
        {
            var pid = 1000 + (t % 4);
            for (var i = 0; i < eventsPerThread; i++)
            {
                var dir = (i % 2 == 0) ? TrafficDirection.Inbound : TrafficDirection.Outbound;
                aggregator.RecordTraffic(MakeEvent(pid, dir, bytesPerEvent));
            }
        })).ToArray();

        await Task.WhenAll(tasks);

        var snapshot = aggregator.FlushSecondTick();
        var expectedTotal = (long)threads * eventsPerThread * bytesPerEvent;
        Assert.Equal(expectedTotal, snapshot.CumulativeRxBytes + snapshot.CumulativeTxBytes);
        Assert.Equal(expectedTotal / 2, snapshot.CumulativeRxBytes);
        Assert.Equal(expectedTotal / 2, snapshot.CumulativeTxBytes);
    }

    private static TrafficEvent MakeEvent(int pid, TrafficDirection direction, int bytes) =>
        new(0, pid, TransportProtocol.Tcp, direction, bytes, LocalIp, 50000, RemoteIp, 443);

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        public long TimestampTicks { get; set; } = 1;
    }

    private sealed class FakeCaptureSource : INetworkCaptureSource
    {
        public event Action<TrafficEvent>? TrafficReceived;
        public long DroppedEventCount { get; set; }
        public bool IsRunning { get; private set; }

        public void Start() => IsRunning = true;
        public void Stop() => IsRunning = false;
        public void Dispose() => Stop();

        public void Emit(int pid, TransportProtocol protocol, TrafficDirection direction, int bytes)
        {
            TrafficReceived?.Invoke(new TrafficEvent(0, pid, protocol, direction, bytes, LocalIp, 50000, RemoteIp, 443));
        }
    }

    private sealed class FakeMetadataResolver : Dictionary<int, ProcessMetadata>, IProcessMetadataResolver
    {
        public ProcessMetadata Resolve(int processId, long startTimeTicks, string? fallbackImageName = null)
        {
            if (TryGetValue(processId, out var metadata))
            {
                return metadata;
            }

            return new ProcessMetadata(processId, startTimeTicks, $@"C:\Apps\app{processId}.exe", $"app{processId}", $"App {processId}", false, []);
        }

        public void Evict(int processId) => Remove(processId);
    }
}
