using DataMeter.Core;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public class CoreSmokeTests
{
    [Fact]
    public void SessionState_ContainsExpectedLifecycleValues()
    {
        var values = Enum.GetNames<SessionState>();

        Assert.Equal(["Idle", "Running", "Paused", "Stopped"], values);
    }

    [Fact]
    public void SystemClock_ReturnsUtcNowAndMonotonicTicks()
    {
        IClock clock = new SystemClock();

        var firstTicks = clock.TimestampTicks;
        var now = clock.UtcNow;
        var secondTicks = clock.TimestampTicks;

        Assert.Equal(TimeSpan.Zero, now.Offset);
        Assert.True(secondTicks >= firstTicks);
    }

    [Fact]
    public void AppMetadata_UsesNamedEtwSession()
    {
        Assert.Equal("DataMeter", AppMetadata.AppName);
        Assert.Equal("DataMeter-EtwSession", AppMetadata.EtwSessionName);
    }
}
