using System.Collections.Concurrent;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Core.Engine;

public sealed class DnsCorrelationCache
{
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromMinutes(30);

    private readonly IClock _clock;
    private readonly long _ttlTicks;
    private readonly ConcurrentDictionary<(int ProcessId, IpAddressKey Address), CacheEntry> _byPid = new();
    private readonly ConcurrentDictionary<IpAddressKey, CacheEntry> _global = new();

    public DnsCorrelationCache(IClock clock, TimeSpan? ttl = null)
    {
        ArgumentNullException.ThrowIfNull(clock);

        _clock = clock;
        var resolvedTtl = ttl ?? DefaultTtl;
        if (resolvedTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), "TTL must be positive.");
        }

        _ttlTicks = resolvedTtl.Ticks;
    }

    public int PidEntryCount => _byPid.Count;
    public int GlobalEntryCount => _global.Count;

    public void Record(DnsRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var normalized = DomainNormalizer.NormalizeDomain(record.Domain);
        if (normalized is null || record.Addresses.Count == 0)
        {
            return;
        }

        var nowTicks = _clock.UtcNow.UtcTicks;
        var expiresAtTicks = SafeAddTicks(nowTicks, _ttlTicks);
        var entry = new CacheEntry(normalized, expiresAtTicks);

        foreach (var address in record.Addresses)
        {
            if (address.IsUnspecified || address.IsLoopback || address.IsMulticast || address.IsBroadcast)
            {
                continue;
            }

            if (record.ProcessId > 0)
            {
                _byPid[(record.ProcessId, address)] = entry;
            }

            _global[address] = entry;
        }
    }

    public void WarmStart(IEnumerable<DnsRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        foreach (var record in records)
        {
            Record(record);
        }
    }

    public bool TryResolve(int processId, IpAddressKey remoteAddress, out string domain)
    {
        var nowTicks = _clock.UtcNow.UtcTicks;

        if (processId > 0 && _byPid.TryGetValue((processId, remoteAddress), out var pidEntry))
        {
            if (nowTicks <= pidEntry.ExpiresAtTicks)
            {
                pidEntry.ExpiresAtTicks = SafeAddTicks(nowTicks, _ttlTicks);
                domain = pidEntry.Domain;
                return true;
            }

            _byPid.TryRemove((processId, remoteAddress), out _);
        }

        if (_global.TryGetValue(remoteAddress, out var globalEntry))
        {
            if (nowTicks <= globalEntry.ExpiresAtTicks)
            {
                globalEntry.ExpiresAtTicks = SafeAddTicks(nowTicks, _ttlTicks);
                domain = globalEntry.Domain;
                return true;
            }

            _global.TryRemove(remoteAddress, out _);
        }

        domain = string.Empty;
        return false;
    }

    public void PruneExpired()
    {
        var nowTicks = _clock.UtcNow.UtcTicks;

        foreach (var (key, entry) in _byPid)
        {
            if (nowTicks > entry.ExpiresAtTicks)
            {
                _byPid.TryRemove(key, out _);
            }
        }

        foreach (var (key, entry) in _global)
        {
            if (nowTicks > entry.ExpiresAtTicks)
            {
                _global.TryRemove(key, out _);
            }
        }
    }

    public void Clear()
    {
        _byPid.Clear();
        _global.Clear();
    }

    private static long SafeAddTicks(long startTicks, long deltaTicks)
    {
        return long.MaxValue - startTicks <= deltaTicks
            ? long.MaxValue
            : startTicks + deltaTicks;
    }

    private sealed class CacheEntry(string domain, long expiresAtTicks)
    {
        private long _expiresAtTicks = expiresAtTicks;

        public string Domain { get; } = domain;

        public long ExpiresAtTicks
        {
            get => Volatile.Read(ref _expiresAtTicks);
            set => Volatile.Write(ref _expiresAtTicks, value);
        }
    }
}
