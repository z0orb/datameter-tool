using DataMeter.Core.Engine;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public class ProcessGrouperTests
{
    [Fact]
    public void ResolveGroup_GroupsSameExecutableCaseInsensitively()
    {
        var p1 = new ProcessMetadata(100, 1, @"C:\Apps\Thorium\thorium.exe", "thorium", "Thorium Browser", false, []);
        var p2 = new ProcessMetadata(101, 2, @"c:/apps/thorium/THORIUM.EXE", "thorium", "Thorium Browser", false, []);

        var g1 = ProcessGrouper.ResolveGroup(p1);
        var g2 = ProcessGrouper.ResolveGroup(p2);

        Assert.Equal(g1.AppKey, g2.AppKey);
        Assert.False(g1.IsService);
        Assert.Equal("Thorium Browser", g1.DisplayName);
    }

    [Fact]
    public void ResolveGroup_SeparatesSvchostByResolvedServiceNames()
    {
        var wu = new ProcessMetadata(200, 1, @"C:\Windows\System32\svchost.exe", "svchost", "Windows Update", true, ["Windows Update (wuauserv)"]);
        var dosvc = new ProcessMetadata(201, 1, @"C:\Windows\System32\svchost.exe", "svchost", "Delivery Optimization", true, ["Delivery Optimization (DoSvc)"]);

        var gWu = ProcessGrouper.ResolveGroup(wu);
        var gDo = ProcessGrouper.ResolveGroup(dosvc);

        Assert.NotEqual(gWu.AppKey, gDo.AppKey);
        Assert.True(gWu.IsService);
        Assert.True(gDo.IsService);
        Assert.StartsWith(ProcessGrouper.ServiceKeyPrefix, gWu.AppKey);
    }

    [Fact]
    public void ResolveGroup_HandlesSystemAndUnknownProcesses()
    {
        var system = ProcessGrouper.ResolveGroup(new ProcessMetadata(4, 0, "", "System", "System", false, []));
        var unknown = ProcessGrouper.ResolveGroup(new ProcessMetadata(9999, 0, "", "", "", false, []));

        Assert.Equal(ProcessGrouper.SystemAppKey, system.AppKey);
        Assert.Equal("Unknown (PID 9999)", unknown.DisplayName);
    }
}
