using System.Collections.Concurrent;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Core.Engine;

public sealed class SessionAggregator
{
    private const int MaxRemoteIpsPerPid = 256;
    private const int MaxTopDomainsPerApp = 25;
    private const int DnsPruneIntervalTicks = 60;
    private const int ExitedPruneGraceSeconds = 5;

    private readonly TrafficFilter _trafficFilter;
    private readonly IProcessMetadataResolver _metadataResolver;
    private readonly IClock _clock;
    private readonly DnsCorrelationCache? _dnsCache;
    private readonly IWindowTitleMonitor? _windowTitleMonitor;

    // Hot-path lock-free per-PID counters (zero heap allocations after first PID sighting).
    private readonly ConcurrentDictionary<int, PidCounters> _pendingCounters = new();
    private readonly ConcurrentDictionary<int, ProcessLifecycleInfo> _processLifecycle = new();

    // Accessed only on the 1 Hz FlushSecondTick / Reset thread (guarded by _flushLock).
    private readonly object _flushLock = new();
    private readonly Dictionary<(int Pid, long StartTimeTicks), ProcessAccumulator> _accumulators = new();
    private readonly Dictionary<int, long> _activePidStartTimes = new();
    private readonly Dictionary<int, int> _exitedPidSinceSecond = new();
    private readonly Dictionary<string, (long PeakRx, long PeakTx)> _peakRatesByApp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (long ForegroundBytes, long BackgroundBytes)> _focusBytesByApp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, DomainAccumulator>> _domainTotalsByApp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<DomainTrafficSummary>> _cachedDomainSummariesByApp = new(StringComparer.OrdinalIgnoreCase);

    private int _acceptingTraffic;
    private int _activeSeconds;
    private long _cumulativeRxBytes;
    private long _cumulativeTxBytes;
    private SessionState _state = SessionState.Idle;

    public SessionAggregator(
        TrafficFilter trafficFilter,
        IProcessMetadataResolver metadataResolver,
        IClock clock,
        DnsCorrelationCache? dnsCache = null,
        IWindowTitleMonitor? windowTitleMonitor = null)
    {
        ArgumentNullException.ThrowIfNull(trafficFilter);
        ArgumentNullException.ThrowIfNull(metadataResolver);
        ArgumentNullException.ThrowIfNull(clock);

        _trafficFilter = trafficFilter;
        _metadataResolver = metadataResolver;
        _clock = clock;
        _dnsCache = dnsCache;
        _windowTitleMonitor = windowTitleMonitor;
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

        // Bound per-PID remote IP map size; overflow routes to default (unresolved).
        var ipKey = counters.RemoteIpCounters.ContainsKey(trafficEvent.RemoteAddress)
            || counters.RemoteIpCount < MaxRemoteIpsPerPid
            ? trafficEvent.RemoteAddress
            : default;

        var ipCounters = counters.RemoteIpCounters.GetOrAdd(
            ipKey,
            static (_, parent) =>
            {
                Interlocked.Increment(ref parent.RemoteIpCount);
                return new IpByteCounters();
            },
            counters);

        if (trafficEvent.Direction == TrafficDirection.Inbound)
        {
            Interlocked.Add(ref ipCounters.RxBytes, bytes);
        }
        else
        {
            Interlocked.Add(ref ipCounters.TxBytes, bytes);
        }

        Volatile.Write(ref counters.HasPendingIpBytes, 1);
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
            _exitedPidSinceSecond.Clear();
            _peakRatesByApp.Clear();
            _focusBytesByApp.Clear();
            _domainTotalsByApp.Clear();
            _cachedDomainSummariesByApp.Clear();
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

            var (foregroundAppKey, foregroundWindowTitle) = SampleForegroundApp();
            var tickRatesByPid = new Dictionary<(int Pid, long StartTimeTicks), (long Rx, long Tx)>();
            var tickSamplesByApp = new Dictionary<string, AppTickAccumulator>(StringComparer.OrdinalIgnoreCase);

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
                    if (Interlocked.Exchange(ref counters.HasPendingIpBytes, 0) != 0)
                    {
                        DrainRemoteIpCountersNoOp(counters);
                    }

                    continue;
                }

                Volatile.Write(ref counters.HasPendingIpBytes, 0);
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

                if (lifecycle is { IsExited: false })
                {
                    _exitedPidSinceSecond.Remove(pid);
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

                if (!tickSamplesByApp.TryGetValue(acc.AppKey, out var appTick))
                {
                    var isForeground = foregroundAppKey is not null
                        && string.Equals(acc.AppKey, foregroundAppKey, StringComparison.OrdinalIgnoreCase);

                    appTick = new AppTickAccumulator(
                        acc.AppKey,
                        acc.DisplayName,
                        acc.IsService,
                        isForeground,
                        isForeground ? foregroundWindowTitle : null);
                    tickSamplesByApp[acc.AppKey] = appTick;
                }

                appTick.TcpRxBytes += tcpRx;
                appTick.TcpTxBytes += tcpTx;
                appTick.UdpRxBytes += udpRx;
                appTick.UdpTxBytes += udpTx;

                DrainRemoteIpCounters(pid, acc.AppKey, counters, appTick.Domains);
            }

            foreach (var appTick in tickSamplesByApp.Values)
            {
                var appTickTotal = appTick.TcpRxBytes + appTick.TcpTxBytes + appTick.UdpRxBytes + appTick.UdpTxBytes;
                var prevFocus = _focusBytesByApp.GetValueOrDefault(appTick.AppKey);
                _focusBytesByApp[appTick.AppKey] = appTick.IsForeground
                    ? (prevFocus.ForegroundBytes + appTickTotal, prevFocus.BackgroundBytes)
                    : (prevFocus.ForegroundBytes, prevFocus.BackgroundBytes + appTickTotal);
            }

            if (secondOffset % DnsPruneIntervalTicks == 0)
            {
                _dnsCache?.PruneExpired();
            }

            // Propagate exit notifications even if the exited process had no traffic in this tick,
            // and prune exited PID tracking maps after the grace period while keeping _accumulators intact.
            List<(int Pid, ProcessLifecycleInfo Lifecycle)>? pidsToPrune = null;
            foreach (var (pid, lifecycle) in _processLifecycle)
            {
                if (!lifecycle.IsExited)
                {
                    _exitedPidSinceSecond.Remove(pid);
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

                if (!_exitedPidSinceSecond.TryGetValue(pid, out var exitedSince))
                {
                    _exitedPidSinceSecond[pid] = secondOffset;
                }
                else if (secondOffset - exitedSince >= ExitedPruneGraceSeconds && CanPruneExitedPid(pid))
                {
                    pidsToPrune ??= [];
                    pidsToPrune.Add((pid, lifecycle));
                }
            }

            if (pidsToPrune is not null)
            {
                foreach (var (pid, lifecycle) in pidsToPrune)
                {
                    if (_processLifecycle.TryRemove(new KeyValuePair<int, ProcessLifecycleInfo>(pid, lifecycle)))
                    {
                        _pendingCounters.TryRemove(pid, out _);
                        _exitedPidSinceSecond.Remove(pid);
                    }
                }
            }

            _cumulativeRxBytes += tickRx;
            _cumulativeTxBytes += tickTx;

            var apps = BuildAppSummaries(tickRatesByPid);
            var appSamples = BuildAppSecondSamples(secondOffset, tickSamplesByApp);

            return new SecondTickSnapshot(
                secondOffset,
                _clock.UtcNow,
                _state,
                tickRx,
                tickTx,
                _cumulativeRxBytes,
                _cumulativeTxBytes,
                droppedEventCount,
                apps,
                foregroundAppKey,
                foregroundWindowTitle,
                appSamples);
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

            var focusBytes = _focusBytesByApp.GetValueOrDefault(group.AppKey);
            if (!_cachedDomainSummariesByApp.TryGetValue(group.AppKey, out var topDomains))
            {
                topDomains = BuildDomainSummaries(
                    _domainTotalsByApp.GetValueOrDefault(group.AppKey),
                    MaxTopDomainsPerApp);
                _cachedDomainSummariesByApp[group.AppKey] = topDomains;
            }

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
                group.Processes,
                focusBytes.ForegroundBytes,
                focusBytes.BackgroundBytes,
                topDomains));
        }

        summaries.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        return summaries;
    }

    private (string? AppKey, string? WindowTitle) SampleForegroundApp()
    {
        if (_windowTitleMonitor is null)
        {
            return (null, null);
        }

        WindowSample? sample;
        try
        {
            sample = _windowTitleMonitor.GetForegroundWindow();
        }
        catch
        {
            return (null, null);
        }

        if (sample is null || sample.ProcessId <= 0)
        {
            return (null, null);
        }

        _processLifecycle.TryGetValue(sample.ProcessId, out var lifecycle);
        var startTimeTicks = lifecycle?.StartTimeTicks ?? 0;
        var metadata = _metadataResolver.Resolve(sample.ProcessId, startTimeTicks, lifecycle?.ImageName);
        var (appKey, _, _, _) = ProcessGrouper.ResolveGroup(metadata);
        var title = string.IsNullOrEmpty(sample.SanitizedTitle) ? null : sample.SanitizedTitle;
        return (appKey, title);
    }

    private void DrainRemoteIpCounters(
        int pid,
        string appKey,
        PidCounters counters,
        Dictionary<string, DomainAccumulator> tickDomains)
    {
        if (!_domainTotalsByApp.TryGetValue(appKey, out var cumulativeDomains))
        {
            cumulativeDomains = new Dictionary<string, DomainAccumulator>(StringComparer.Ordinal);
            _domainTotalsByApp[appKey] = cumulativeDomains;
        }

        foreach (var (remoteIp, ipCounters) in counters.RemoteIpCounters)
        {
            var rx = Interlocked.Exchange(ref ipCounters.RxBytes, 0);
            var tx = Interlocked.Exchange(ref ipCounters.TxBytes, 0);
            if (rx == 0 && tx == 0)
            {
                continue;
            }

            string domainKey;
            if (!remoteIp.IsUnspecified
                && _dnsCache is not null
                && _dnsCache.TryResolve(pid, remoteIp, out var resolved))
            {
                domainKey = resolved;
            }
            else
            {
                domainKey = DomainNormalizer.UnresolvedDomainKey;
            }

            AddDomainBytes(tickDomains, domainKey, rx, tx);
            AddDomainBytes(cumulativeDomains, domainKey, rx, tx);
            _cachedDomainSummariesByApp.Remove(appKey);
        }
    }

    private bool CanPruneExitedPid(int pid)
    {
        if (!_pendingCounters.TryGetValue(pid, out var counters))
        {
            return true;
        }

        return Volatile.Read(ref counters.TcpRxBytes) == 0
            && Volatile.Read(ref counters.TcpTxBytes) == 0
            && Volatile.Read(ref counters.UdpRxBytes) == 0
            && Volatile.Read(ref counters.UdpTxBytes) == 0
            && Volatile.Read(ref counters.HasPendingIpBytes) == 0;
    }

    private static void DrainRemoteIpCountersNoOp(PidCounters counters)
    {
        foreach (var (_, ipCounters) in counters.RemoteIpCounters)
        {
            Interlocked.Exchange(ref ipCounters.RxBytes, 0);
            Interlocked.Exchange(ref ipCounters.TxBytes, 0);
        }
    }

    private static void AddDomainBytes(Dictionary<string, DomainAccumulator> map, string domainKey, long rx, long tx)
    {
        if (!map.TryGetValue(domainKey, out var acc))
        {
            acc = new DomainAccumulator();
            map[domainKey] = acc;
        }

        acc.RxBytes += rx;
        acc.TxBytes += tx;
        acc.HitCount++;
    }

    private static List<DomainTrafficSummary> BuildDomainSummaries(
        Dictionary<string, DomainAccumulator>? domainMap,
        int maxCount)
    {
        if (domainMap is null || domainMap.Count == 0)
        {
            return [];
        }

        var list = new List<DomainTrafficSummary>(domainMap.Count);
        foreach (var (domainKey, acc) in domainMap)
        {
            list.Add(new DomainTrafficSummary(
                domainKey,
                DomainNormalizer.FormatDisplayLabel(domainKey),
                acc.RxBytes,
                acc.TxBytes,
                acc.HitCount));
        }

        list.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : string.Compare(a.Domain, b.Domain, StringComparison.Ordinal);
        });

        if (list.Count > maxCount)
        {
            list.RemoveRange(maxCount, list.Count - maxCount);
        }

        return list;
    }

    private static List<AppSecondSample> BuildAppSecondSamples(
        int secondOffset,
        Dictionary<string, AppTickAccumulator> tickSamplesByApp)
    {
        if (tickSamplesByApp.Count == 0)
        {
            return [];
        }

        var samples = new List<AppSecondSample>(tickSamplesByApp.Count);
        foreach (var appTick in tickSamplesByApp.Values)
        {
            samples.Add(new AppSecondSample(
                secondOffset,
                appTick.AppKey,
                appTick.DisplayName,
                appTick.IsService,
                appTick.TcpRxBytes,
                appTick.TcpTxBytes,
                appTick.UdpRxBytes,
                appTick.UdpTxBytes,
                appTick.IsForeground,
                appTick.ForegroundWindowTitle,
                BuildDomainSummaries(appTick.Domains, MaxTopDomainsPerApp)));
        }

        samples.Sort(static (a, b) =>
        {
            var cmp = b.TotalBytes.CompareTo(a.TotalBytes);
            return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });

        return samples;
    }

    private sealed class IpByteCounters
    {
        public long RxBytes;
        public long TxBytes;
    }

    private sealed class PidCounters
    {
        public long TcpRxBytes;
        public long TcpTxBytes;
        public long UdpRxBytes;
        public long UdpTxBytes;
        public int HasPendingIpBytes;
        public int RemoteIpCount;
        public ConcurrentDictionary<IpAddressKey, IpByteCounters> RemoteIpCounters { get; } = new();
    }

    private sealed class DomainAccumulator
    {
        public long RxBytes { get; set; }
        public long TxBytes { get; set; }
        public int HitCount { get; set; }
    }

    private sealed class AppTickAccumulator(
        string appKey,
        string displayName,
        bool isService,
        bool isForeground,
        string? foregroundWindowTitle)
    {
        public string AppKey { get; } = appKey;
        public string DisplayName { get; } = displayName;
        public bool IsService { get; } = isService;
        public bool IsForeground { get; } = isForeground;
        public string? ForegroundWindowTitle { get; } = foregroundWindowTitle;
        public long TcpRxBytes { get; set; }
        public long TcpTxBytes { get; set; }
        public long UdpRxBytes { get; set; }
        public long UdpTxBytes { get; set; }
        public Dictionary<string, DomainAccumulator> Domains { get; } = new(StringComparer.Ordinal);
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
