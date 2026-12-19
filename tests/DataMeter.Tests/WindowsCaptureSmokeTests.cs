using DataMeter.Capture.Etw;
using DataMeter.Capture.Window;
using DataMeter.Core.Abstractions;

namespace DataMeter.Tests;

public sealed class WindowsCaptureSmokeTests
{
    [Fact]
    public void DnsCacheWarmStarter_ReadLocalCache_DoesNotThrow()
    {
        var starter = new DnsCacheWarmStarter(new SystemClock());
        var records = starter.ReadLocalCache();

        Assert.NotNull(records);
        foreach (var record in records)
        {
            Assert.False(string.IsNullOrWhiteSpace(record.Domain));
            Assert.NotEmpty(record.Addresses);
        }
    }

    [Fact]
    public void Win32ForegroundMonitor_GetForegroundWindow_DoesNotThrow()
    {
        var monitor = new Win32ForegroundMonitor(new SystemClock());
        var sample = monitor.GetForegroundWindow();

        if (sample is not null)
        {
            Assert.True(sample.ProcessId > 0);
            Assert.NotNull(sample.SanitizedTitle);
        }
    }
}
