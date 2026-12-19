using System.Net;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public class TrafficFilterTests
{
    private static readonly IpAddressKey TetherIp = IpAddressKey.FromIPAddress(IPAddress.Parse("10.126.180.26"));
    private static readonly IpAddressKey WifiIp = IpAddressKey.FromIPAddress(IPAddress.Parse("192.168.1.50"));
    private static readonly IpAddressKey VirtualIp = IpAddressKey.FromIPAddress(IPAddress.Parse("172.26.32.1"));
    private static readonly IpAddressKey PublicIp = IpAddressKey.FromIPAddress(IPAddress.Parse("1.1.1.1"));
    private static readonly IpAddressKey LoopbackIp = IpAddressKey.FromIPAddress(IPAddress.Parse("127.0.0.1"));

    private static AdapterInfo CreateAdapter(string id, AdapterKind kind, bool isPhysical, IpAddressKey ip) =>
        new(id, id, id, kind, true, isPhysical, null, MeteredStatus.Unmetered, [ip]);

    private static TrafficEvent CreateEvent(IpAddressKey local, IpAddressKey remote, int bytes = 1500) =>
        new(0, 1234, TransportProtocol.Tcp, TrafficDirection.Inbound, bytes, local, 50000, remote, 443);

    [Fact]
    public void ShouldCount_DropsLoopbackMulticastBroadcastAndLinkLocal()
    {
        var filter = new TrafficFilter();
        filter.UpdateAdapters([CreateAdapter("usb", AdapterKind.UsbTethering, true, TetherIp)]);

        Assert.False(filter.ShouldCount(CreateEvent(LoopbackIp, PublicIp)));
        Assert.False(filter.ShouldCount(CreateEvent(TetherIp, LoopbackIp)));
        Assert.False(filter.ShouldCount(CreateEvent(TetherIp, IpAddressKey.FromIPAddress(IPAddress.Parse("224.0.0.1")))));
        Assert.False(filter.ShouldCount(CreateEvent(TetherIp, IpAddressKey.FromIPAddress(IPAddress.Parse("255.255.255.255")))));
        Assert.False(filter.ShouldCount(CreateEvent(TetherIp, IpAddressKey.FromIPAddress(IPAddress.Parse("169.254.1.2")))));
        Assert.False(filter.ShouldCount(CreateEvent(TetherIp, PublicIp, bytes: 0)));
    }

    [Fact]
    public void ShouldCount_RespectsExcludePrivateLanToggle()
    {
        var filter = new TrafficFilter();
        filter.UpdateAdapters([CreateAdapter("wifi", AdapterKind.Wifi, true, WifiIp)]);

        var lanRemote = IpAddressKey.FromIPAddress(IPAddress.Parse("192.168.1.1"));
        Assert.False(filter.ShouldCount(CreateEvent(WifiIp, lanRemote)));

        filter.UpdateOptions(new TrafficFilterOptions(ExcludePrivateLan: false));
        Assert.True(filter.ShouldCount(CreateEvent(WifiIp, lanRemote)));
    }

    [Fact]
    public void ShouldCount_AllInternetAdapters_ExcludesVirtualAdapter()
    {
        var filter = new TrafficFilter();
        filter.UpdateAdapters(
        [
            CreateAdapter("usb", AdapterKind.UsbTethering, true, TetherIp),
            CreateAdapter("veth", AdapterKind.Virtual, false, VirtualIp),
        ]);

        Assert.True(filter.ShouldCount(CreateEvent(TetherIp, PublicIp)));
        Assert.False(filter.ShouldCount(CreateEvent(VirtualIp, PublicIp)));
    }

    [Fact]
    public void ShouldCount_SpecificAdapter_MatchesOnlySelectedAdapter()
    {
        var filter = new TrafficFilter();
        filter.UpdateAdapters(
        [
            CreateAdapter("usb", AdapterKind.UsbTethering, true, TetherIp),
            CreateAdapter("wifi", AdapterKind.Wifi, true, WifiIp),
        ]);
        filter.UpdateOptions(new TrafficFilterOptions(AdapterSelectionMode.SpecificAdapter, "usb"));

        Assert.True(filter.ShouldCount(CreateEvent(TetherIp, PublicIp)));
        Assert.False(filter.ShouldCount(CreateEvent(WifiIp, PublicIp)));
    }
}
