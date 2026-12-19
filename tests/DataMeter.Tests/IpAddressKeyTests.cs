using System.Net;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public class IpAddressKeyTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.255.255.254", true)]
    [InlineData("::1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2001:4860:4860::8888", false)]
    public void IsLoopback_ClassifiesAddressesCorrectly(string ip, bool expected)
    {
        var key = IpAddressKey.FromIPAddress(IPAddress.Parse(ip));

        Assert.Equal(expected, key.IsLoopback);
    }

    [Theory]
    [InlineData("224.0.0.1", true)]
    [InlineData("239.255.255.250", true)]
    [InlineData("ff02::1", true)]
    [InlineData("1.1.1.1", false)]
    public void IsMulticast_ClassifiesAddressesCorrectly(string ip, bool expected)
    {
        var key = IpAddressKey.FromIPAddress(IPAddress.Parse(ip));

        Assert.Equal(expected, key.IsMulticast);
    }

    [Theory]
    [InlineData("255.255.255.255", true)]
    [InlineData("192.168.1.255", false)]
    [InlineData("10.0.0.1", false)]
    public void IsBroadcast_ClassifiesAddressesCorrectly(string ip, bool expected)
    {
        var key = IpAddressKey.FromIPAddress(IPAddress.Parse(ip));

        Assert.Equal(expected, key.IsBroadcast);
    }

    [Theory]
    [InlineData("169.254.1.1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("10.0.0.1", false)]
    public void IsLinkLocal_ClassifiesAddressesCorrectly(string ip, bool expected)
    {
        var key = IpAddressKey.FromIPAddress(IPAddress.Parse(ip));

        Assert.Equal(expected, key.IsLinkLocal);
    }

    [Theory]
    [InlineData("10.126.180.26", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.254", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.1.10", true)]
    [InlineData("fc00::1", true)]
    [InlineData("fd12:3456:789a::1", true)]
    [InlineData("1.1.1.1", false)]
    public void IsPrivateLan_ClassifiesAddressesCorrectly(string ip, bool expected)
    {
        var key = IpAddressKey.FromIPAddress(IPAddress.Parse(ip));

        Assert.Equal(expected, key.IsPrivateLan);
    }

    [Fact]
    public void FromIPv6Bytes_UnwrapsIPv4MappedAddress()
    {
        var mapped = IPAddress.Parse("::ffff:10.126.180.26");
        var v4 = IPAddress.Parse("10.126.180.26");

        var mappedKey = IpAddressKey.FromIPAddress(mapped);
        var v4Key = IpAddressKey.FromIPAddress(v4);

        Assert.False(mappedKey.IsIPv6);
        Assert.Equal(v4Key, mappedKey);
    }

    [Fact]
    public void FromIPv4NetworkOrder_MatchesFromIPAddress()
    {
        var fromBytes = IpAddressKey.FromIPv4Bytes([1, 1, 1, 1]);
        var fromAddr = IpAddressKey.FromIPAddress(IPAddress.Parse("1.1.1.1"));

        Assert.Equal(fromAddr, fromBytes);
        Assert.Equal("1.1.1.1", fromBytes.ToString());
    }
}
