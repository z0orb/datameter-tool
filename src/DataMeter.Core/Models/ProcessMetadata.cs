namespace DataMeter.Core.Models;

public sealed record ProcessMetadata(
    int ProcessId,
    long StartTimeTicks,
    string ExecutablePath,
    string ProcessName,
    string DisplayName,
    bool IsServiceHost,
    IReadOnlyList<string> ServiceNames);
