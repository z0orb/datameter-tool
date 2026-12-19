namespace DataMeter.Core.Models;

public sealed record WindowSample(
    int ProcessId,
    string? RawTitle,
    string SanitizedTitle,
    long TimestampTicks);
