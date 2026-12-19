using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class TimeWindowInspectorTests
{
    [Fact]
    public void Inspect_AggregatesWindowContributorsTitlesActionsAndDomains()
    {
        var report = BuildSampleReport();

        var result = TimeWindowInspector.Inspect(report, 10, 12);

        Assert.Equal(10, result.StartSecond);
        Assert.Equal(12, result.EndSecond);
        Assert.Equal(3, result.DurationSeconds);
        Assert.Equal(5_000_000, result.TotalRxBytes);
        Assert.Equal(200_000, result.TotalTxBytes);
        Assert.Equal(3_100_000, result.PeakBps);

        Assert.Equal(2, result.Contributors.Count);
        Assert.Equal("Thorium Browser", result.Contributors[0].DisplayName);
        Assert.Equal(4_150_000, result.Contributors[0].TotalBytes);
        Assert.Equal("Discord", result.Contributors[1].DisplayName);

        Assert.Contains("Thorium Browser: r/pathofexile2 - Reddit", result.ForegroundTitles);
        Assert.Single(result.OverlappingActions);
        Assert.Contains(result.TopDomains, d => d.Domain == "v.redd.it");
    }

    [Fact]
    public void Inspect_ClampsOutOfRangeAndReversedBounds()
    {
        var report = BuildSampleReport();

        var result = TimeWindowInspector.Inspect(report, 999, -5);

        Assert.Equal(1, result.StartSecond);
        Assert.Equal(12, result.EndSecond);
    }

    private static SessionReport BuildSampleReport()
    {
        var domains = new List<DomainTrafficSummary>
        {
            new("v.redd.it", "Reddit Video (v.redd.it)", 4_000_000, 100_000, 6),
        };

        var apps = new List<AppTrafficSummary>
        {
            new("thorium.exe", "Thorium Browser", @"C:\Apps\thorium.exe", false, [], 4_000_000, 150_000, 0, 0, 3_000_000, 100_000, 4_000_000, 150_000, 0, 0, 10, 12, false, [], 4_150_000, 0, domains),
            new("discord.exe", "Discord", @"C:\Apps\discord.exe", false, [], 1_000_000, 50_000, 0, 0, 1_000_000, 50_000, 0, 0, 1_000_000, 50_000, 10, 12, false, [], 0, 1_050_000, []),
        };

        var timeline = new List<SessionTimelineEntry>
        {
            new(1, 0, 0, null, null, null),
            new(10, 3_000_000, 100_000, "thorium.exe", "thorium.exe", "r/pathofexile2 - Reddit"),
            new(11, 1_000_000, 50_000, "thorium.exe", "thorium.exe", "r/pathofexile2 - Reddit"),
            new(12, 1_000_000, 50_000, "discord.exe", "thorium.exe", "r/pathofexile2 - Reddit"),
        };

        var samples = new List<SessionAppSampleRecord>
        {
            new(10, "thorium.exe", 3_000_000, 100_000, 0, 3_100_000),
            new(11, "thorium.exe", 1_000_000, 50_000, 0, 1_050_000),
            new(12, "discord.exe", 1_000_000, 50_000, 1_050_000, 0),
        };

        var actions = new List<ActionSegment>
        {
            new("thorium.exe", "Thorium Browser", ActionCategory.ForegroundBrowsingMedia, "Foreground Browsing / Media", "r/pathofexile2 - Reddit", domains, 10, 11, 4_000_000, 150_000, 2_075_000, 3_100_000, 0, 1.0, AttributionConfidence.High),
        };

        var session = new SessionRecord(
            1,
            new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 19, 10, 0, 12, TimeSpan.Zero),
            12,
            AdapterSelectionMode.AllInternetAdapters,
            null,
            "All Internet Adapters",
            AdapterKind.Other,
            true,
            5_000_000,
            200_000,
            SessionStatus.Completed,
            string.Empty,
            "Thorium Browser");

        return new SessionReport(session, apps, timeline, samples, actions, [], []);
    }
}
