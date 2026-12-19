using System.Net;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class DomainNormalizerTests
{
    [Theory]
    [InlineData("V.REDD.IT.", "v.redd.it")]
    [InlineData("  sin1.discord.media  ", "sin1.discord.media")]
    [InlineData("rr2---sn-4g5e6nsz.googlevideo.com.", "rr2---sn-4g5e6nsz.googlevideo.com")]
    public void NormalizeDomain_CleansValidDomains(string input, string expected)
    {
        Assert.Equal(expected, DomainNormalizer.NormalizeDomain(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("127.0.0.1")]
    [InlineData("8.8.8.8")]
    [InlineData("localhost")]
    [InlineData("printer.local")]
    [InlineData("1.0.0.127.in-addr.arpa")]
    public void NormalizeDomain_RejectsInvalidOrLocalEntries(string? input)
    {
        Assert.Null(DomainNormalizer.NormalizeDomain(input));
    }

    [Theory]
    [InlineData("v.redd.it", "Reddit Video (v.redd.it)")]
    [InlineData("i.redd.it", "Reddit Images (i.redd.it)")]
    [InlineData("sin1.discord.media", "Discord Media (sin1.discord.media)")]
    [InlineData("rr1---sn-abc.googlevideo.com", "YouTube Video (googlevideo.com)")]
    [InlineData("cache1-sgp1.steamcontent.com", "Steam CDN (cache1-sgp1.steamcontent.com)")]
    [InlineData("dl.delivery.mp.microsoft.com", "Windows Update / Delivery Optimization (dl.delivery.mp.microsoft.com)")]
    [InlineData(DomainNormalizer.UnresolvedDomainKey, DomainNormalizer.UnresolvedDisplayLabel)]
    [InlineData("example.org", "example.org")]
    public void FormatDisplayLabel_FormatsKnownAndFallbackDomains(string domain, string expected)
    {
        Assert.Equal(expected, DomainNormalizer.FormatDisplayLabel(domain));
    }

    [Fact]
    public void ParseQueryResults_ExtractsIPv4AndIPv6AndSkipsCnameTokens()
    {
        const string raw = "type: 5 cdn.example.com;151.101.65.140;::ffff:151.101.65.140;2606:4700::1;0.0.0.0;";
        var parsed = DomainNormalizer.ParseQueryResults(raw);

        Assert.Equal(2, parsed.Count);
        Assert.Equal(IpAddressKey.FromIPAddress(IPAddress.Parse("151.101.65.140")), parsed[0]);
        Assert.Equal(IpAddressKey.FromIPAddress(IPAddress.Parse("2606:4700::1")), parsed[1]);
    }
}
