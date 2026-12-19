using System.Net.NetworkInformation;
using System.Net.Sockets;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;
using Windows.Networking.Connectivity;

namespace DataMeter.Capture.Network;

public sealed class WindowsAdapterMonitor : IAdapterMonitor
{
    private readonly object _sync = new();
    private IReadOnlyList<AdapterInfo> _currentAdapters = [];
    private bool _disposed;

    public WindowsAdapterMonitor()
    {
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkInformation.NetworkStatusChanged += OnWinRtNetworkStatusChanged;
        Refresh();
    }

    public event Action<IReadOnlyList<AdapterInfo>>? AdaptersChanged;
    public IReadOnlyList<AdapterInfo> CurrentAdapters => Volatile.Read(ref _currentAdapters);

    public IReadOnlyList<AdapterInfo> Refresh()
    {
        List<AdapterInfo> result;
        lock (_sync)
        {
            if (_disposed)
            {
                return _currentAdapters;
            }

            result = EnumerateAdapters();
            Volatile.Write(ref _currentAdapters, result);
        }

        AdaptersChanged?.Invoke(result);
        return result;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkInformation.NetworkStatusChanged -= OnWinRtNetworkStatusChanged;
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        Refresh();
    }

    private void OnWinRtNetworkStatusChanged(object sender)
    {
        Refresh();
    }

    private static List<AdapterInfo> EnumerateAdapters()
    {
        var profilesByAdapterId = new Dictionary<Guid, ConnectionProfile>();
        try
        {
            foreach (var profile in NetworkInformation.GetConnectionProfiles())
            {
                var adapterId = profile.NetworkAdapter?.NetworkAdapterId ?? Guid.Empty;
                if (adapterId != Guid.Empty)
                {
                    profilesByAdapterId[adapterId] = profile;
                }
            }
        }
        catch
        {
            // WinRT profile lookup is best-effort; still enumerate NetworkInterface entries.
        }

        var adapters = new List<AdapterInfo>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (IsFilterNoisePseudoAdapter(ni))
            {
                continue;
            }

            var kind = ClassifyAdapter(ni);
            var isUp = ni.OperationalStatus == OperationalStatus.Up;
            var isPhysicalInternet = kind is AdapterKind.Wifi
                or AdapterKind.UsbTethering
                or AdapterKind.Ethernet
                or AdapterKind.MobileBroadband
                or AdapterKind.Vpn;

            Guid.TryParse(ni.Id, out var idGuid);
            profilesByAdapterId.TryGetValue(idGuid, out var profile);

            string? ssid = null;
            var meteredStatus = MeteredStatus.Unknown;
            if (profile is not null)
            {
                if (kind == AdapterKind.Wifi && !string.IsNullOrWhiteSpace(profile.ProfileName))
                {
                    ssid = profile.ProfileName;
                }

                meteredStatus = ReadMeteredStatus(profile);
            }

            var localAddresses = new List<IpAddressKey>();
            try
            {
                foreach (var unicast in ni.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                    {
                        localAddresses.Add(IpAddressKey.FromIPAddress(unicast.Address));
                    }
                }
            }
            catch
            {
                // Skip unreadable IP properties.
            }

            adapters.Add(new AdapterInfo(
                ni.Id,
                ni.Name,
                ni.Description,
                kind,
                isUp,
                isPhysicalInternet,
                ssid,
                meteredStatus,
                localAddresses));
        }

        adapters.Sort(static (a, b) =>
        {
            var upCmp = b.IsUp.CompareTo(a.IsUp);
            if (upCmp != 0)
            {
                return upCmp;
            }

            var physCmp = b.IsPhysicalInternet.CompareTo(a.IsPhysicalInternet);
            return physCmp != 0 ? physCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        return adapters;
    }

    private static bool IsFilterNoisePseudoAdapter(NetworkInterface ni)
    {
        var desc = ni.Description;
        var name = ni.Name;

        // Windows 11 exposes dozens of WFP, QoS, Filter Driver, and WAN Miniport pseudo-interfaces with no IPs.
        return ContainsIgnoreCase(desc, "LightWeight Filter")
            || ContainsIgnoreCase(desc, "QoS Packet Scheduler")
            || ContainsIgnoreCase(desc, "Filter Driver")
            || ContainsIgnoreCase(desc, "Virtual Switch Extension")
            || ContainsIgnoreCase(desc, "WAN Miniport")
            || ContainsIgnoreCase(desc, "Wi-Fi Direct Virtual Adapter")
            || ContainsIgnoreCase(desc, "Teredo Tunneling")
            || ContainsIgnoreCase(desc, "IP-HTTPS Platform")
            || ContainsIgnoreCase(desc, "6to4 Adapter")
            || ContainsIgnoreCase(name, "vSwitch (");
    }

    private static AdapterKind ClassifyAdapter(NetworkInterface ni)
    {
        if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
        {
            return AdapterKind.Loopback;
        }

        var desc = ni.Description;
        var name = ni.Name;

        if (ContainsIgnoreCase(desc, "Hyper-V")
            || ContainsIgnoreCase(desc, "vEthernet")
            || ContainsIgnoreCase(desc, "WSL")
            || ContainsIgnoreCase(desc, "Docker")
            || ContainsIgnoreCase(desc, "VMware")
            || ContainsIgnoreCase(desc, "VirtualBox")
            || ContainsIgnoreCase(name, "vEthernet"))
        {
            return AdapterKind.Virtual;
        }

        if (ContainsIgnoreCase(desc, "Remote NDIS")
            || ContainsIgnoreCase(desc, "RNDIS")
            || ContainsIgnoreCase(desc, "USB Ethernet")
            || ContainsIgnoreCase(desc, "Apple Mobile Device")
            || ContainsIgnoreCase(desc, "Android")
            || ContainsIgnoreCase(desc, "Tethering"))
        {
            return AdapterKind.UsbTethering;
        }

        if (ni.NetworkInterfaceType is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel
            || ContainsIgnoreCase(desc, "TAP-Windows")
            || ContainsIgnoreCase(desc, "WireGuard")
            || ContainsIgnoreCase(desc, "Wintun")
            || ContainsIgnoreCase(desc, "OpenVPN")
            || ContainsIgnoreCase(desc, "VPN"))
        {
            return AdapterKind.Vpn;
        }

        if (ni.NetworkInterfaceType is NetworkInterfaceType.Wman or NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2)
        {
            return AdapterKind.MobileBroadband;
        }

        if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
        {
            return AdapterKind.Wifi;
        }

        if (ni.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet)
        {
            return AdapterKind.Ethernet;
        }

        return AdapterKind.Other;
    }

    private static MeteredStatus ReadMeteredStatus(ConnectionProfile profile)
    {
        try
        {
            var cost = profile.GetConnectionCost().NetworkCostType;
            return cost switch
            {
                NetworkCostType.Fixed or NetworkCostType.Variable => MeteredStatus.Metered,
                NetworkCostType.Unrestricted => MeteredStatus.Unmetered,
                _ => MeteredStatus.Unknown,
            };
        }
        catch
        {
            return MeteredStatus.Unknown;
        }
    }

    private static bool ContainsIgnoreCase(string source, string value)
    {
        return source.Contains(value, StringComparison.OrdinalIgnoreCase);
    }
}
