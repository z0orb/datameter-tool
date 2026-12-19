namespace DataMeter.Core.Models;

public sealed record SessionReport(
    SessionRecord Session,
    IReadOnlyList<AppTrafficSummary> Apps,
    IReadOnlyList<SessionTimelineEntry> Timeline,
    IReadOnlyList<SessionAppSampleRecord> AppSamples,
    IReadOnlyList<ActionSegment> TopActions,
    IReadOnlyList<SpikeEvent> Spikes,
    IReadOnlyList<SessionAlertRecord> Alerts)
{
    public long PeakRxBps => Timeline.Count == 0 ? 0 : Timeline.Max(static t => t.RxBytes);
    public long PeakTxBps => Timeline.Count == 0 ? 0 : Timeline.Max(static t => t.TxBytes);
    public long PeakTotalBps => Timeline.Count == 0 ? 0 : Timeline.Max(static t => t.TotalBytes);
}
