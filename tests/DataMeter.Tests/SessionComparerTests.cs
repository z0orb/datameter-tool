using DataMeter.Core.Comparison;
using DataMeter.Core.Models;
using Xunit;

namespace DataMeter.Tests;

public sealed class SessionComparerTests
{
    [Theory]
    [InlineData(0, 3600, 0.0)]
    [InlineData(-100, 3600, 0.0)]
    [InlineData(1_000_000, 0, 0.0)]
    [InlineData(1_000_000, -1, 0.0)]
    [InlineData(1_000_000, 3600, 1_000_000.0)]
    [InlineData(1_000_000, 1800, 2_000_000.0)]
    [InlineData(500_000, 60, 30_000_000.0)]
    [InlineData(1_000, 1, 3_600_000.0)]
    public void CalculateBytesPerHour_HandlesBoundariesAndNominalValues(
        long bytes,
        int activeSeconds,
        double expected)
    {
        var actual = SessionComparer.CalculateBytesPerHour(bytes, activeSeconds);

        Assert.Equal(expected, actual, precision: 6);
    }

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(0.0, 100.0, null)]
    [InlineData(100.0, 100.0, 0.0)]
    [InlineData(100.0, 150.0, 50.0)]
    [InlineData(200.0, 100.0, -50.0)]
    public void CalculateDeltaPercent_HandlesZeroBaselineAndSignedDeltas(
        double baseline,
        double comparison,
        double? expected)
    {
        var actual = SessionComparer.CalculateDeltaPercent(baseline, comparison);

        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.NotNull(actual);
            Assert.Equal(expected.Value, actual.Value, precision: 6);
        }
    }

    [Fact]
    public void Compare_ComputesSummaryDeltasAndNormalizedRates()
    {
        var sessionA = CreateReport(
            id: 1,
            activeSeconds: 1800,
            totalRx: 9_000_000,
            totalTx: 1_000_000,
            apps: [],
            actions: []);
        var sessionB = CreateReport(
            id: 2,
            activeSeconds: 3600,
            totalRx: 25_000_000,
            totalTx: 5_000_000,
            apps: [],
            actions: []);

        var result = SessionComparer.Compare(sessionA, sessionB);

        Assert.Equal(10_000_000, result.Summary.SessionATotalBytes);
        Assert.Equal(30_000_000, result.Summary.SessionBTotalBytes);
        Assert.Equal(20_000_000, result.Summary.DeltaTotalBytes);
        Assert.Equal(200.0, result.Summary.DeltaTotalPercent!.Value, precision: 6);
        Assert.Equal(16_000_000, result.Summary.DeltaRxBytes);
        Assert.Equal(4_000_000, result.Summary.DeltaTxBytes);
        Assert.Equal(20_000_000.0, result.Summary.SessionABytesPerHour, precision: 6);
        Assert.Equal(30_000_000.0, result.Summary.SessionBBytesPerHour, precision: 6);
        Assert.Equal(10_000_000.0, result.Summary.DeltaBytesPerHour, precision: 6);
        Assert.Equal(50.0, result.Summary.DeltaBytesPerHourPercent!.Value, precision: 6);
    }

    [Fact]
    public void Compare_IdenticalSessions_ProducesZeroDeltas()
    {
        var app = CreateApp("app:poe2", "Path of Exile 2", rx: 4_000_000, tx: 1_000_000);
        var action = CreateAction("app:poe2", "Path of Exile 2", ActionCategory.OnlineGaming, rx: 4_000_000, tx: 1_000_000);
        var session = CreateReport(1, 3600, 4_000_000, 1_000_000, [app], [action]);

        var result = SessionComparer.Compare(session, session);

        Assert.Equal(0, result.Summary.DeltaTotalBytes);
        Assert.Equal(0.0, result.Summary.DeltaTotalPercent!.Value, precision: 6);
        Assert.Equal(0.0, result.Summary.DeltaBytesPerHour, precision: 6);
        Assert.Single(result.Apps);
        Assert.Equal(0, result.Apps[0].DeltaBytes);
        Assert.Single(result.Categories);
        Assert.Equal(0, result.Categories[0].DeltaBytes);
    }

    [Fact]
    public void Compare_UnionsDisjointAndOverlappingAppsAndSortsByAbsoluteDelta()
    {
        var sessionA = CreateReport(
            id: 1,
            activeSeconds: 3600,
            totalRx: 30_000_000,
            totalTx: 0,
            apps:
            [
                CreateApp("app:thorium", "Thorium Browser", rx: 20_000_000, tx: 0),
                CreateApp("app:steam", "Steam", rx: 10_000_000, tx: 0),
            ],
            actions:
            [
                CreateAction("app:thorium", "Thorium Browser", ActionCategory.ForegroundBrowsingMedia, rx: 20_000_000, tx: 0),
                CreateAction("app:steam", "Steam", ActionCategory.BackgroundBulkDownload, rx: 10_000_000, tx: 0),
            ]);

        var sessionB = CreateReport(
            id: 2,
            activeSeconds: 3600,
            totalRx: 35_000_000,
            totalTx: 0,
            apps:
            [
                CreateApp("app:thorium", "Thorium Browser", rx: 23_000_000, tx: 0),
                CreateApp("app:discord", "Discord", rx: 12_000_000, tx: 0),
            ],
            actions:
            [
                CreateAction("app:thorium", "Thorium Browser", ActionCategory.ForegroundBrowsingMedia, rx: 23_000_000, tx: 0),
                CreateAction("app:discord", "Discord", ActionCategory.LiveStreamVideoUdp, rx: 12_000_000, tx: 0),
            ]);

        var result = SessionComparer.Compare(sessionA, sessionB);

        Assert.Equal(3, result.Apps.Count);
        Assert.Equal("app:discord", result.Apps[0].AppKey);
        Assert.Equal(12_000_000, result.Apps[0].DeltaBytes);
        Assert.Equal("app:steam", result.Apps[1].AppKey);
        Assert.Equal(-10_000_000, result.Apps[1].DeltaBytes);
        Assert.Equal("app:thorium", result.Apps[2].AppKey);
        Assert.Equal(3_000_000, result.Apps[2].DeltaBytes);

        Assert.Equal(3, result.Categories.Count);
        Assert.Equal(ActionCategory.LiveStreamVideoUdp, result.Categories[0].Category);
        Assert.Equal(12_000_000, result.Categories[0].DeltaBytes);
        Assert.Equal(ActionCategory.BackgroundBulkDownload, result.Categories[1].Category);
        Assert.Equal(-10_000_000, result.Categories[1].DeltaBytes);
        Assert.Equal(ActionCategory.ForegroundBrowsingMedia, result.Categories[2].Category);
        Assert.Equal(3_000_000, result.Categories[2].DeltaBytes);
    }

    private static SessionReport CreateReport(
        long id,
        int activeSeconds,
        long totalRx,
        long totalTx,
        IReadOnlyList<AppTrafficSummary> apps,
        IReadOnlyList<ActionSegment> actions)
    {
        var record = new SessionRecord(
            Id: id,
            StartedAtUtc: new DateTimeOffset(2026, 12, 20, 10, (int)id, 0, TimeSpan.Zero),
            EndedAtUtc: new DateTimeOffset(2026, 12, 20, 10, (int)id, 0, TimeSpan.Zero).AddSeconds(Math.Max(0, activeSeconds)),
            ActiveSeconds: activeSeconds,
            AdapterMode: AdapterSelectionMode.AllInternetAdapters,
            AdapterId: null,
            AdapterName: "All Internet Adapters",
            AdapterKind: AdapterKind.Wifi,
            WasMetered: true,
            TotalRxBytes: totalRx,
            TotalTxBytes: totalTx,
            Status: SessionStatus.Completed,
            Note: string.Empty);

        return new SessionReport(record, apps, [], [], actions, [], []);
    }

    private static AppTrafficSummary CreateApp(string appKey, string displayName, long rx, long tx) =>
        new(
            AppKey: appKey,
            DisplayName: displayName,
            ExecutablePath: $"C:\\Apps\\{displayName}.exe",
            IsService: false,
            ServiceNames: [],
            RxBytes: rx,
            TxBytes: tx,
            RateRxBps: 0,
            RateTxBps: 0,
            PeakRxBps: rx,
            PeakTxBps: tx,
            TcpRxBytes: rx,
            TcpTxBytes: tx,
            UdpRxBytes: 0,
            UdpTxBytes: 0,
            FirstSeenSecond: 1,
            LastSeenSecond: 10,
            AllProcessesExited: false,
            Processes: []);

    private static ActionSegment CreateAction(string appKey, string displayName, ActionCategory category, long rx, long tx) =>
        new(
            AppKey: appKey,
            DisplayName: displayName,
            Category: category,
            SummaryLabel: category.ToString(),
            WindowContext: null,
            TopDomains: [],
            StartSecond: 1,
            EndSecond: 10,
            RxBytes: rx,
            TxBytes: tx,
            AvgBps: (rx + tx) / 10,
            PeakBps: rx + tx,
            UdpRatio: 0.0,
            ForegroundRatio: 1.0,
            Confidence: AttributionConfidence.High);
}
