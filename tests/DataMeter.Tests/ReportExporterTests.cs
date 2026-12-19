using System.Text.Json;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class ReportExporterTests
{
    [Fact]
    public void ExportMarkdown_ContainsSectionsAndFormattedTotals()
    {
        var report = BuildReport("App, \"Quoted\" Name");

        var md = ReportExporter.ExportMarkdown(report);

        Assert.Contains("# DataMeter Session Report", md);
        Assert.Contains("## What Dealt the Biggest Blow", md);
        Assert.Contains("## Application Breakdown", md);
        Assert.Contains("PoE2 hotspot test", md);
        Assert.Contains("12.0 MB", md);
    }

    [Fact]
    public void ExportCsv_EscapesCommasAndQuotesPerRfc4180()
    {
        var report = BuildReport("App, \"Quoted\" Name");

        var csv = ReportExporter.ExportCsv(report);

        Assert.Contains("\"App, \"\"Quoted\"\" Name\"", csv);
        Assert.StartsWith("AppKey,DisplayName,", csv);
    }

    [Fact]
    public void ExportJson_ProducesValidCamelCaseJson()
    {
        var report = BuildReport("Thorium Browser");

        var json = ReportExporter.ExportJson(report);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal("Completed", doc.RootElement.GetProperty("session").GetProperty("status").GetString());
        Assert.Equal(12_000_000, doc.RootElement.GetProperty("session").GetProperty("totalRxBytes").GetInt64());
    }

    private static SessionReport BuildReport(string displayName)
    {
        var domains = new List<DomainTrafficSummary>
        {
            new("v.redd.it", "Reddit Video (v.redd.it)", 10_000_000, 100_000, 5),
        };

        var apps = new List<AppTrafficSummary>
        {
            new("app.exe", displayName, @"C:\Apps\app.exe", false, [], 12_000_000, 500_000, 0, 0, 4_000_000, 200_000, 12_000_000, 500_000, 0, 0, 1, 10, false, [], 12_500_000, 0, domains),
        };

        var actions = new List<ActionSegment>
        {
            new("app.exe", displayName, ActionCategory.ForegroundBrowsingMedia, "Foreground Browsing / Media", "Reddit", domains, 1, 10, 12_000_000, 500_000, 1_250_000, 4_000_000, 0, 1.0, AttributionConfidence.High),
        };

        var session = new SessionRecord(
            1,
            new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 19, 10, 0, 10, TimeSpan.Zero),
            10,
            AdapterSelectionMode.SpecificAdapter,
            "wifi-1",
            "Wi-Fi — Hotspot",
            AdapterKind.Wifi,
            true,
            12_000_000,
            500_000,
            SessionStatus.Completed,
            "PoE2 hotspot test",
            displayName);

        return new SessionReport(session, apps, [], [], actions, [], []);
    }
}
