using DataMeter.App.ViewModels;
using DataMeter.Core.Models;
using DataMeter.Tests.TestDoubles;
using Xunit;

namespace DataMeter.Tests;

public sealed class HistoryViewModelTests
{
    [Fact]
    public void Refresh_LoadsSessionsAndFiltersByAdapterMeteredAndSearch()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(1, "Wi-Fi — Hotspot", metered: true, note: "PoE2 solo", topApp: "Path of Exile 2", totalRx: 50_000_000));
        repo.SeedSession(CreateReport(2, "Ethernet", metered: false, note: "Office work", topApp: "Thorium Browser", totalRx: 80_000_000));
        repo.SeedSession(CreateReport(3, "Wi-Fi — Hotspot", metered: true, note: "Discord night", topApp: "Discord", totalRx: 30_000_000));

        var vm = new HistoryViewModel(repo, new StubConfirmationDialogService());
        vm.Refresh();

        Assert.Equal(3, vm.Sessions.Count);
        Assert.Equal("3 sessions", vm.SessionCountText);
        Assert.Contains("Wi-Fi — Hotspot", vm.AdapterFilterOptions);
        Assert.Contains("Ethernet", vm.AdapterFilterOptions);

        vm.MeteredOnly = true;
        Assert.Equal(2, vm.Sessions.Count);

        vm.SelectedAdapterFilter = "Wi-Fi — Hotspot";
        vm.SearchText = "PoE2";
        Assert.Single(vm.Sessions);
        Assert.Equal(1, vm.Sessions[0].Id);
        Assert.Equal("1 session", vm.SessionCountText);
    }

    [Fact]
    public void OpenReportCommand_RaisesOpenReportRequestedWithFullReport()
    {
        var repo = new FakeSessionRepository();
        var seeded = CreateReport(5, "USB Tether", metered: true, note: "evening", topApp: "Discord", totalRx: 12_000_000);
        repo.SeedSession(seeded);

        var vm = new HistoryViewModel(repo, new StubConfirmationDialogService());
        vm.Refresh();
        vm.SelectedSession = vm.Sessions[0];

        SessionReport? received = null;
        vm.OpenReportRequested += r => received = r;

        vm.OpenReportCommand.Execute(null);

        Assert.NotNull(received);
        Assert.Equal(5, received!.Session.Id);
    }

    [Fact]
    public void SaveNoteCommand_PersistsTrimmedNoteAndUpdatesRow()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(7, "Wi-Fi", metered: true, note: "old", topApp: "Steam", totalRx: 20_000_000));

        var vm = new HistoryViewModel(repo, new StubConfirmationDialogService());
        vm.Refresh();
        vm.SelectedSession = vm.Sessions[0];
        vm.EditingNote = "  updated note  ";

        var changedCount = 0;
        vm.HistoryChanged += () => changedCount++;

        vm.SaveNoteCommand.Execute(null);

        Assert.Equal("updated note", repo.GetSessionReport(7)!.Session.Note);
        Assert.Equal("updated note", vm.Sessions[0].Note);
        Assert.Equal("Note saved.", vm.FeedbackText);
        Assert.Equal(1, changedCount);
    }

    [Fact]
    public void DeleteSessionCommand_WhenCancelled_LeavesSessionUntouched()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(9, "Wi-Fi", metered: true, note: "keep", topApp: "Discord", totalRx: 10_000_000));
        var confirm = new StubConfirmationDialogService { ResultToReturn = false };

        var vm = new HistoryViewModel(repo, confirm);
        vm.Refresh();
        vm.SelectedSession = vm.Sessions[0];

        vm.DeleteSessionCommand.Execute(null);

        Assert.Single(confirm.Prompts);
        Assert.Single(vm.Sessions);
        Assert.NotNull(repo.GetSessionReport(9));
    }

    [Fact]
    public void DeleteSessionCommand_WhenConfirmed_DeletesFromRepositoryAndCollection()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(9, "Wi-Fi", metered: true, note: "remove", topApp: "Discord", totalRx: 10_000_000));
        var confirm = new StubConfirmationDialogService { ResultToReturn = true };

        var vm = new HistoryViewModel(repo, confirm);
        vm.Refresh();
        vm.SelectedSession = vm.Sessions[0];

        var changedCount = 0;
        vm.HistoryChanged += () => changedCount++;

        vm.DeleteSessionCommand.Execute(null);

        Assert.Single(confirm.Prompts);
        Assert.Empty(vm.Sessions);
        Assert.Null(repo.GetSessionReport(9));
        Assert.Equal("Session deleted.", vm.FeedbackText);
        Assert.Equal(1, changedCount);
    }

    private static SessionReport CreateReport(
        long id,
        string adapterName,
        bool metered,
        string note,
        string topApp,
        long totalRx)
    {
        var record = new SessionRecord(
            Id: id,
            StartedAtUtc: new DateTimeOffset(2026, 12, 20, 10, (int)id, 0, TimeSpan.Zero),
            EndedAtUtc: new DateTimeOffset(2026, 12, 20, 10, (int)id, 0, TimeSpan.Zero).AddMinutes(10),
            ActiveSeconds: 600,
            AdapterMode: AdapterSelectionMode.SpecificAdapter,
            AdapterId: adapterName,
            AdapterName: adapterName,
            AdapterKind: AdapterKind.Wifi,
            WasMetered: metered,
            TotalRxBytes: totalRx,
            TotalTxBytes: 1_000_000,
            Status: SessionStatus.Completed,
            Note: note,
            TopAppName: topApp);

        return new SessionReport(record, [], [], [], [], [], []);
    }
}
