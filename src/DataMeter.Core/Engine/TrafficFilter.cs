using System.Collections.Frozen;
using DataMeter.Core.Models;

namespace DataMeter.Core.Engine;

public sealed class TrafficFilter
{
    private FrozenDictionary<IpAddressKey, AdapterInfo> _localIpToAdapter =
        FrozenDictionary<IpAddressKey, AdapterInfo>.Empty;

    private TrafficFilterOptions _options = new();

    public TrafficFilterOptions Options => Volatile.Read(ref _options);

    public void UpdateOptions(TrafficFilterOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Interlocked.Exchange(ref _options, options);
    }

    public void UpdateAdapters(IReadOnlyList<AdapterInfo> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);

        var map = new Dictionary<IpAddressKey, AdapterInfo>();
        foreach (var adapter in adapters)
        {
            foreach (var ip in adapter.LocalAddresses)
            {
                if (ip.IsUnspecified || ip.IsLoopback || ip.IsMulticast || ip.IsBroadcast)
                {
                    continue;
                }

                // Prefer up physical internet adapters if the same IP appears on multiple entries.
                if (!map.TryGetValue(ip, out var existing)
                    || (!existing.IsPhysicalInternet && adapter.IsPhysicalInternet)
                    || (!existing.IsUp && adapter.IsUp))
                {
                    map[ip] = adapter;
                }
            }
        }

        Interlocked.Exchange(ref _localIpToAdapter, map.ToFrozenDictionary());
    }

    public bool ShouldCount(in TrafficEvent trafficEvent)
    {
        if (trafficEvent.ByteCount <= 0)
        {
            return false;
        }

        var local = trafficEvent.LocalAddress;
        var remote = trafficEvent.RemoteAddress;

        if (local.IsLoopback || remote.IsLoopback)
        {
            return false;
        }

        if (remote.IsMulticast || remote.IsBroadcast || remote.IsLinkLocal)
        {
            return false;
        }

        if (local.IsMulticast || local.IsBroadcast)
        {
            return false;
        }

        var options = Volatile.Read(ref _options);
        if (options.ExcludePrivateLan && remote.IsPrivateLan)
        {
            return false;
        }

        var ipMap = Volatile.Read(ref _localIpToAdapter);
        if (options.Mode == AdapterSelectionMode.SpecificAdapter)
        {
            if (string.IsNullOrEmpty(options.SelectedAdapterId))
            {
                return false;
            }

            if (!ipMap.TryGetValue(local, out var matched))
            {
                return false;
            }

            return string.Equals(matched.Id, options.SelectedAdapterId, StringComparison.OrdinalIgnoreCase);
        }

        // AllInternetAdapters mode: drop traffic bound to known virtual/loopback adapters.
        if (ipMap.TryGetValue(local, out var adapter))
        {
            return adapter.IsPhysicalInternet;
        }

        // If adapter map has not been populated yet or DHCP just rotated before the event fired,
        // avoid silently dropping real non-loopback internet traffic.
        return !local.IsLinkLocal;
    }
}
