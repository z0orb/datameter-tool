using System.Diagnostics;

namespace DataMeter.Core.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    long TimestampTicks { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public long TimestampTicks => Stopwatch.GetTimestamp();
}
