namespace DataMeter.Core.Models;

public readonly record struct ProcessLifecycleEvent(
    int ProcessId,
    long StartTimeTicks,
    string? ImageName,
    bool IsExited);
