using System.Collections.Concurrent;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;

namespace DataMeter.Core.Engine;

public sealed class SessionAggregator
{
    private readonly TrafficFilter _trafficFilter;
    private readonly IProcessMetadataResolver _metadataResolver;
    private readonly IClock _clock;

    // Hot-path lock-free per-PID counters (zero heap allocations after first PID sighting).
    private readonly ConcurrentDictionary<int, PidCounters> _pendingCounters = new();
    private readonly ConcurrentDictionary<int, ProcessLifecycleInfo> _processLifecycle = new();

    // Accessed only on the 1 Hz FlushSecondTick / Reset thread (guarded by _flushLock).
    private readonly object _flushLock = new();
    private readonly Dictionary<(int Pid, long StartTimeTicks), ProcessAccumulator> _accumulators = new();
    private readonly Dictionary<int, long> _activePidStartTimes = new();

    private int _acceptingTraffic;
    private int _activeSeconds;
    private long _cumulativeRxBytes;
    private long _cumulativeTxBytes;
    private SessionState _state = SessionState.Idle;

    public SessionAggregator(
        TrafficFilter trafficFilter,
        IProcessMetadataResolver metadataResolver,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(trafficFilter);
        ArgumentNullException.ThrowIfNull(metadataResolver);
        ArgumentNullException.ThrowIfNull(clock);

        _trafficFilter = trafficFilter;
        _metadataResolver = metadataResolver;
        _clock = clock;
    }

    public bool IsAcceptingTraffic => Volatile.Read(ref _acceptingTraffic) == 1;

    public void SetState(SessionState state)
    {
        lock (_flushLock)
        {
            _state = state;
        }
    }

    public void SetAcceptingTraffic(bool accepting)
    {
        Volatile.Write(ref _acceptingTraffic, accepting ? 1 : 0);
    }

    public void RecordTraffic(in TrafficEvent trafficEvent)
    {
        if (Volatile.Read(ref _acceptingTraffic) != 1)
        {
            return;
        }

        if (!_trafficFilter.ShouldCount(in trafficEvent))
        {
            return;
        }

        var counters = _pendingCounters.GetOrAdd(trafficEvent.ProcessId, static _ => new PidCounters());
        var bytes = (long)trafficEvent.ByteCount;

        if (trafficEvent.Protocol == TransportProtocol.Tcp)
        {
            if (trafficEvent.Direction == TrafficDirection.Inbound)
            {
                Interlocked.Add(ref counters.TcpRxBytes, bytes);
            }
            else
            {
                Interlocked.Add(ref counters.TcpTxBytes, bytes);
            }
        }
        else
        {
            if (trafficEvent.Direction == TrafficDirection.Inbound)
            {
                Interlocked.Add(ref counters.UdpRxBytes, bytes);
            }
            else
            {
                Interlocked.Add(ref counters.UdpTxBytes, bytes);
            }
        }
    }

    public void RecordProcessEvent(in ProcessLifecycleEvent lifecycleEvent)
    {
        _processLifecycle.AddOrUpdate(
            lifecycleEvent.ProcessId,
            static (_, evt) => new ProcessLifecycleInfo(evt.StartTimeTicks, evt.ImageName, evt.IsExited),
            static (_, existing, evt) =>
            {
                if (evt.IsExited)
                {
                    return existing with { IsExited = true };
                }

                // New process start (including PID reuse).
                return new ProcessLifecycleInfo(evt.StartTimeTicks, evt.ImageName ?? existing.ImageName, false);
            },
            lifecycleEvent);
    }

    public void Reset()
    {
        lock (_flushLock)
        {
            _pendingCounters.Clear();
            _accumulators.Clear();
            _activePidStartTimes.Clear();
            _peakRatesByApp.Clear();
            _activeSeconds = 0;
            _cumulativeRxBytes = 0;
            _cumulativeTxBytes = 0;
            _state = SessionState.Idle;
            Volatile.Write(ref _acceptingTraffic, 0);
        }
    }

    public SecondTickSnapshot FlushSecondTick(long droppedEventCount = 0)
    {
        lock (_flushLock)
        {
            _activeSeconds++;
            var secondOffset = _activeSeconds;
            long tickRx = 0;
            long tickTx = 0;

            var tickRatesByPid = new Dictionary<(int Pid, long StartTimeTicks), (long Rx, long Tx)>();

            // Drain pending counters atomically for every PID seen so far.
            foreach (var (pid, counters) in _pendingCounters)
            {
                var tcpRx = Interlocked.Exchange(ref counters.TcpRxBytes, 0);
                var tcpTx = Interlocked.Exchange(ref counters.TcpTxBytes, 0);
                var udpRx = Interlocked.Exchange(ref counters.UdpRxBytes, 0);
                var udpTx = Interlocked.Exchange(ref counters.UdpTxBytes, 0);

                var rx = tcpRx + udpRx;
                var tx = tcpTx + udpTx;
                if (rx == 0 && tx == 0)
                {
                    continue;
                }

                tickRx += rx;
                tickTx += tx;

                _processLifecycle.TryGetValue(pid, out var lifecycle);
                var startTimeTicks = lifecycle?.StartTimeTicks ?? 0;

                // Handle PID reuse: if a new start time arrived for an existing PID, mark the previous entry exited.
                if (_activePidStartTimes.TryGetValue(pid, out var prevStartTime) && prevStartTime != startTimeTicks && startTimeTicks != 0)
                {
                    if (_accumulators.TryGetValue((pid, prevStartTime), out var prevAcc))
                    {
                        prevAcc.Exited = true;
                    }
                }

                var key = (pid, startTimeTicks);
                if (!_accumulators.TryGetValue(key, out var acc))
                {
                    var metadata = _metadataResolver.Resolve(pid, startTimeTicks, lifecycle?.ImageName);
                    var (appKey, displayName, isService, serviceNames) = ProcessGrouper.ResolveGroup(metadata);

                    acc = new ProcessAccumulator(
                        pid,
                        startTimeTicks,
                        appKey,
                        displayName,
                        metadata.ExecutablePath,
                        isService,
                        serviceNames,
                        secondOffset);
                    _accumulators[key] = acc;
                }

                _activePidStartTimes[pid] = startTimeTicks;
                acc.TcpRxBytes += tcpRx;
                acc.TcpTxBytes += tcpTx;
                acc.UdpRxBytes += udpRx;
                acc.UdpTxBytes += udpTx;
                acc.LastSeenSecond = secondOffset;
                acc.Exited = lifecycle?.IsExited ?? false;

                tickRatesByPid[key] = (rx, tx);
            }

            // Propagate exit notifications even if the exited process had no traffic in this tick.
            foreach (var (pid, lifecycle) in _processLifecycle)
            {
                if (!lifecycle.IsExited)
                {
                    continue;
                }

                var key = (pid, lifecycle.StartTimeTicks);
                if (_accumulators.TryGetValue(key, out var acc))
                {
                    acc.Exited = true;
                }
                else if (_activePidStartTimes.TryGetValue(pid, out var activeStart)
                    && _accumulators.TryGetValue((pid, activeStart), out var activeAcc))
                {
                    activeAcc.Exited = true;
                }
            }

            _cumulativeRxBytes += tickRx;
            _cumulativeTxBytes += tickTx;

            var apps = BuildAppSummaries(tickRatesByPid);

            return new SecondTickSnapshot(
                secondOffset,
                _clock.UtcNow,
                _state,
                tickRx,
                tickTx,
                _cumulativeRxBytes,
                _cumulativeTxBytes,
                droppedEventCount,
                apps);
        }
    }

    private List<AppTrafficSummary> BuildAppSummaries(Dictionary<(int Pid, long StartTimeTicks), (long Rx, long Tx)> tickRatesByPid)
    {
        var groups = new Dictionary<string, AppGroupAccumulator>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, acc) in _accumulators)
        {
            if (!groups.TryGetValue(acc.AppKey, out var group))
            {
                group = new AppGroupAccumulator(
                    acc.AppKey,
                    acc.DisplayName,
                    acc.ExecutablePath,
                    acc.IsService,
                    acc.ServiceNames,
                    acc.FirstSeenSecond,
                    acc.LastSeenSecond);
                groups[acc.AppKey] = group;
            }

            tickRatesByPid.TryGetValue(key, out var tickRate);
            group.TcpRxBytes += acc.TcpRxBytes;
            group.TcpTxBytes += acc.TcpTxBytes;
            group.UdpRxBytes += acc.UdpRxBytes;
            group.UdpTxBytes += acc.UdpTxBytes;
            group.RateRxBps += tickRate.Rx;
            group.RateTxBps += tickRate.Tx;
            group.FirstSeenSecond = Math.Min(group.FirstSeenSecond, acc.FirstSeenSecond);
            group.LastSeenSecond = Math.Max(group.LastSeenSecond, acc.LastSeenSecond);
            if (!acc.Exited)
            {
                group.AllExited = false;
            }

            group.Processes.Add(new ProcessTrafficSnapshot(
                acc.ProcessId,
                acc.StartTimeTicks,
                acc.TcpRxBytes + acc.UdpRxBytes,
                acc.TcpTxBytes + acc.UdpTxBytes,
                tickRate.Rx,
                tickRate.Tx,
                acc.Exited));
        }

        // Update peak rates per app group across ticks.
        var summaries = new List<AppTrafficSummary>(groups.Count);
        foreach (var group in groups.Values)
        {
            var prevPeak = _peakRatesByApp.GetValueOrDefault(group.AppKey);
            var peakRx = Math.Max(prevPeak.PeakRx, group.RateRxBps);
            var peakTx = Math.Max(prevPeak.PeakTx, group.RateTxBps);
            _peakRatesByApp[group.AppKey] = (peakRx, peakTx);

            group.Processes.Sort(static (a, b) => (b.RxBytes + b.TxBytes).CompareTo(a.RxBytes + a.TxBytes));

            summaries.Add(new AppTrafficSummary(
                group.AppKey,
                group.DisplayName,
                group.ExecutablePath,
                group.IsService,
                group.ServiceNames,
                group.TcpRxBytes + group.UdpRxBytes,
                group.TcpTxBytes + group.UdpTxBytes,
                group.RateRxBps,
                group.RateTxBps,
                peakRx,
                peakTx,
                group.TcpRxBytes,
                group.TcpTxBytes,
                group.UdpRxBytes,
                group.UdpTxBytes,
                group.FirstSeenSecond,
                group.LastSeenSecond,
                group.AllExited,
                group.Processes));
        }

        summaries.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        return summaries;
    }

    private readonly Dictionary<string, (long PeakRx, long PeakTx)> _peakRatesByApp = new(StringComparer.OrdinalIgnoreCase);

    private sealed class PidCounters
    {
        public long TcpRxBytes;
        public long TcpTxBytes;
        public long UdpRxBytes;
        public long UdpTxBytes;
    }

    private sealed record ProcessLifecycleInfo(long StartTimeTicks, string? ImageName, bool IsExited);

    private sealed class ProcessAccumulator(
        int processId,
        long startTimeTicks,
        string appKey,
        string displayName,
        string executablePath,
        bool isService,
        IReadOnlyList<string> serviceNames,
        int firstSeenSecond)
    {
        public int ProcessId { get; } = processId;
        public long StartTimeTicks { get; } = startTimeTicks;
        public string AppKey { get; } = appKey;
        public string DisplayName { get; } = displayName;
        public string ExecutablePath { get; } = executablePath;
        public bool IsService { get; } = isService;
        public IReadOnlyList<string> ServiceNames { get; } = serviceNames;
        public int FirstSeenSecond { get; } = firstSeenSecond;
        public int LastSeenSecond { get; set; } = firstSeenSecond;
        public bool Exited { get; set; }
        public long TcpRxBytes { get; set; }
        public long TcpTxBytes { get; set; }
        public long UdpRxBytes { get; set; }
        public long UdpTxBytes { get; set; }
    }

    private sealed class AppGroupAccumulator(
        string appKey,
        string displayName,
        string executablePath,
        bool isService,
        IReadOnlyList<string> serviceNames,
        int firstSeenSecond,
        int lastSeenSecond)
    {
        public string AppKey { get; } = appKey;
        public string DisplayName { get; } = displayName;
        public string ExecutablePath { get; } = executablePath;
        public bool IsService { get; } = isService;
        public IReadOnlyList<string> ServiceNames { get; } = serviceNames;
        public int FirstSeenSecond { get; set; } = firstSeenSecond;
        public int LastSeenSecond { get; set; } = lastSeenSecond;
        public bool AllExited { get; set; } = true;
        public long TcpRxBytes { get; set; }
        public long TcpTxBytes { get; set; }
        public long UdpRxBytes { get; set; }
        public long UdpTxBytes { get; set; }
        public long RateRxBps { get; set; }
        public long RateTxBps { get; set; }
        public List<ProcessTrafficSnapshot> Processes { get; } = [];
    }
}
