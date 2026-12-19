namespace DataMeter.Core.Models;

public sealed record AttributionReport(
    IReadOnlyList<ActionSegment> TopActions,
    IReadOnlyList<SpikeEvent> Spikes);
