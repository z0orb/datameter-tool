using System.IO;
using DataMeter.App.Services;
using DataMeter.App.ViewModels;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;
using DataMeter.Storage;

namespace DataMeter.Tests;

public sealed class SessionReportViewModelTests
{
    [Fact]
    public void LoadReport_PopulatesKpisActionsSpikesAndSelectsTopApp()
    {
        var repo = new FakeSessionRepository();
        var exporter = new FakeReportExportService();
        var vm = new SessionReportViewModel(repo, exporter);
        var loadedFired = false;
        vm.ReportLoaded += () => loadedFired = true;

        vm.LoadReport(BuildSampleReport());

        Assert.True(loadedFired);
        Assert.True(vm.HasReport);
        Assert.Equal("00:12", vm.DurationText);
        Assert.Equal("7.20 MB", vm.TotalBytesText);
        Assert.Equal("Metered", vm.MeteredBadgeText);
        Assert.Single(vm.TopActions);
        Assert.Single(vm.Spikes);
        Assert.NotNull(vm.SelectedApp);
        Assert.Equal("Thorium Browser", vm.SelectedApp.DisplayName);
        Assert.Single(vm.SelectedApp.Domains);
    }

    [Fact]
    public void SelectAction_UpdatesInspectorAndRaisesRangeChanged()
    {
        var repo = new FakeSessionRepository();
        var exporter = new FakeReportExportService();
        var vm = new SessionReportViewModel(repo, exporter);
        vm.LoadReport(BuildSampleReport());

        (int? Start, int? End) lastRange = default;
        vm.SelectedRangeChanged += (s, e) => lastRange = (s, e);

        vm.SelectActionCommand.Execute(vm.TopActions[0]);

        Assert.True(vm.HasSelection);
        Assert.Equal(10, lastRange.Start);
        Assert.Equal(12, lastRange.End);
        Assert.Contains("00:10–00:12", vm.InspectorRangeText);
        Assert.Single(vm.InspectorContributors);
        Assert.Equal("Thorium Browser", vm.InspectorContributors[0].DisplayName);
        Assert.Contains("Thorium Browser: r/pathofexile2 - Reddit", vm.InspectorForegroundTitles);
    }

    [Fact]
    public void SaveNote_AndExports_DelegateToRepositoryAndExportService()
    {
        var repo = new FakeSessionRepository();
        var exporter = new FakeReportExportService
        {
            SavePathToReturn = Path.Combine(Path.GetTempPath(), "export-test.out"),
        };
        var vm = new SessionReportViewModel(repo, exporter);
        vm.LoadReport(BuildSampleReport());

        vm.SessionNote = "Reddit + Discord check";
        vm.SaveNoteCommand.Execute(null);
        Assert.Equal((42L, "Reddit + Discord check"), repo.LastNoteUpdate);

        vm.CopyMarkdownCommand.Execute(null);
        Assert.Contains("# DataMeter Session Report", exporter.LastClipboardText);

        vm.ExportCsvCommand.Execute(null);
        Assert.StartsWith("AppKey,DisplayName,", exporter.LastWrittenContent);

        vm.ExportJsonCommand.Execute(null);
        Assert.Contains("\"displayName\": \"Thorium Browser\"", exporter.LastWrittenContent);
    }

    private static SessionReport BuildSampleReport()
    {
        var domains = new List<DomainTrafficSummary>
        {
            new("v.redd.it", "Reddit Video (v.redd.it)", 6_800_000, 150_000, 8),
        };

        var apps = new List<AppTrafficSummary>
        {
            new("thorium.exe", "Thorium Browser", @"C:\Apps\thorium.exe", false, [], 7_000_000, 200_000, 0, 0, 4_000_000, 100_000, 7_000_000, 200_000, 0, 0, 10, 12, false, [], 7_200_000, 0, domains),
        };

        var timeline = new List<SessionTimelineEntry>
        {
            new(10, 4_000_000, 100_000, "thorium.exe", "thorium.exe", "r/pathofexile2 - Reddit"),
            new(11, 2_000_000, 50_000, "thorium.exe", "thorium.exe", "r/pathofexile2 - Reddit"),
            new(12, 1_000_000, 50_000, "thorium.exe", "thorium.exe", "r/pathofexile2 - Reddit"),
        };

        var samples = new List<SessionAppSampleRecord>
        {
            new(10, "thorium.exe", 4_000_000, 100_000, 0, 4_100_000),
            new(11, "thorium.exe", 2_000_000, 50_000, 0, 2_050_000),
            new(12, "thorium.exe", 1_000_000, 50_000, 0, 1_050_000),
        };

        var actions = new List<ActionSegment>
        {
            new("thorium.exe", "Thorium Browser", ActionCategory.ForegroundBrowsingMedia, "Foreground Browsing / Media", "r/pathofexile2 - Reddit", domains, 10, 12, 7_000_000, 200_000, 2_400_000, 4_100_000, 0, 1.0, AttributionConfidence.High),
        };

        var spikes = new List<SpikeEvent>
        {
            new(10, 12, 7_200_000, 7_000_000, 200_000, 4_100_000, "thorium.exe", "Thorium Browser", ActionCategory.ForegroundBrowsingMedia, "Foreground Browsing / Media", "r/pathofexile2 - Reddit", domains),
        };

        var session = new SessionRecord(
            42,
            new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 19, 10, 0, 12, TimeSpan.Zero),
            12,
            AdapterSelectionMode.SpecificAdapter,
            "wifi-1",
            "Wi-Fi — Hotspot",
            AdapterKind.Wifi,
            true,
            7_000_000,
            200_000,
            SessionStatus.Completed,
            string.Empty,
            "Thorium Browser");

        return new SessionReport(session, apps, timeline, samples, actions, spikes, []);
    }

    private sealed class FakeSessionRepository : ISessionRepository
    {
        public (long SessionId, string Note)? LastNoteUpdate { get; private set; }

        public void Initialize() { }
        public IReadOnlyList<SessionRecord> RecoverInterruptedSessions(DateTimeOffset recoveredAtUtc) => [];
        public long CreateSession(SessionMetadata metadata) => 1;
        public void FlushBatch(long sessionId, IReadOnlyList<SecondTickSnapshot> ticks) { }
        public void CompleteSession(long sessionId, DateTimeOffset endedAtUtc, IReadOnlyList<SecondTickSnapshot> remainingTicks, AttributionReport attribution) { }
        public void UpdateSessionNote(long sessionId, string note) => LastNoteUpdate = (sessionId, note);
        public SessionReport? GetSessionReport(long sessionId) => null;
        public IReadOnlyList<SessionRecord> ListSessions() => [];
        public void DeleteSession(long sessionId) { }
    }

    private sealed class FakeReportExportService : IReportExportService
    {
        public string? LastClipboardText { get; private set; }
        public string? SavePathToReturn { get; set; }
        public string? LastWrittenPath { get; private set; }
        public string? LastWrittenContent { get; private set; }

        public void CopyTextToClipboard(string text) => LastClipboardText = text;
        public string? PromptSaveFile(string defaultFileName, string filter) => SavePathToReturn;
        public void WriteAllText(string path, string content)
        {
            LastWrittenPath = path;
            LastWrittenContent = content;
        }
    }
}
