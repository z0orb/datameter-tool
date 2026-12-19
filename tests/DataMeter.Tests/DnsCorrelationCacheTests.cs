using System.Net;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Engine;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class DnsCorrelationCacheTests
{
    [Fact]
    public void TryResolve_PrefersPerPidOverGlobalFallback()
    {
        var clock = new FakeClock();
        var cache = new DnsCorrelationCache(clock, TimeSpan.FromMinutes(30));
        var ip = IpAddressKey.FromIPAddress(IPAddress.Parse("104.16.132.229"));

        cache.Record(new DnsRecord(100, "shared-a.example.com", [ip], clock.UtcNow.UtcTicks));
        cache.Record(new DnsRecord(200, "shared-b.example.com", [ip], clock.UtcNow.UtcTicks));

        Assert.True(cache.TryResolve(100, ip, out var pid100Domain));
        Assert.Equal("shared-a.example.com", pid100Domain);

        Assert.True(cache.TryResolve(200, ip, out var pid200Domain));
        Assert.Equal("shared-b.example.com", pid200Domain);

        Assert.True(cache.TryResolve(999, ip, out var fallbackDomain));
        Assert.Equal("shared-b.example.com", fallbackDomain);
    }

    [Fact]
    public void TryResolve_SlidingTtlExtendsAndExpiresAfterInactivity()
    {
        var clock = new FakeClock();
        var cache = new DnsCorrelationCache(clock, TimeSpan.FromMinutes(30));
        var ip = IpAddressKey.FromIPAddress(IPAddress.Parse("151.101.1.140"));

        cache.Record(new DnsRecord(42, "v.redd.it", [ip], clock.UtcNow.UtcTicks));

        // Hit at +20 min slides TTL to +50 min.
        clock.Advance(TimeSpan.FromMinutes(20));
        Assert.True(cache.TryResolve(42, ip, out var domain));
        Assert.Equal("v.redd.it", domain);

        // Still valid at +45 min.
        clock.Advance(TimeSpan.FromMinutes(25));
        Assert.True(cache.TryResolve(42, ip, out _));

        // Expires after 31 min of inactivity.
        clock.Advance(TimeSpan.FromMinutes(31));
        Assert.False(cache.TryResolve(42, ip, out _));
    }

    [Fact]
    public void WarmStart_PopulatesGlobalEntriesAndPruneRemovesExpired()
    {
        var clock = new FakeClock();
        var cache = new DnsCorrelationCache(clock, TimeSpan.FromMinutes(5));
        var ip = IpAddressKey.FromIPAddress(IPAddress.Parse("162.159.130.233"));

        cache.WarmStart([new DnsRecord(0, "discord.com", [ip], clock.UtcNow.UtcTicks)]);
        Assert.Equal(0, cache.PidEntryCount);
        Assert.Equal(1, cache.GlobalEntryCount);

        clock.Advance(TimeSpan.FromMinutes(6));
        cache.PruneExpired();
        Assert.Equal(0, cache.GlobalEntryCount);
    }

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        public long TimestampTicks => UtcNow.UtcTicks;

        public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
    }
}
