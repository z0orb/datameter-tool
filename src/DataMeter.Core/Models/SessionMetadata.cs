namespace DataMeter.Core.Models;

public sealed record SessionMetadata(
    DateTimeOffset StartedAtUtc,
    AdapterSelectionMode AdapterMode,
    string? AdapterId,
    string AdapterName,
    AdapterKind AdapterKind,
    bool WasMetered);
