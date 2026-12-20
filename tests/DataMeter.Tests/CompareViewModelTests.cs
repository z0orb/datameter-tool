using DataMeter.App.ViewModels;
using DataMeter.Core.Models;
using DataMeter.Tests.TestDoubles;
using Xunit;

namespace DataMeter.Tests;

public sealed class CompareViewModelTests
{
    [Fact]
    public void Refresh_WithFewerThanTwoSessions_ShowsEmptyState()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(1, 3600, 10_000_000, 0, "app:a", "App A"));

        var vm = new CompareViewModel(repo);
        vm.Refresh();

        Assert.False(vm.HasComparison);
        Assert.Single(vm.SessionOptions);
        Assert.Contains("two sessions", vm.EmptyStateMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Refresh_WithTwoSessions_AutoSelectsLatestPairAndComputesDeltas()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(1, 3600, 10_000_000, 0, "app:a", "Alpha"));
        repo.SeedSession(CreateReport(2, 3600, 25_000_000, 0, "app:a", "Alpha"));

        var vm = new CompareViewModel(repo);
        vm.Refresh();

        Assert.True(vm.HasComparison);
        Assert.Equal(1, vm.SelectedSessionA!.SessionId);
        Assert.Equal(2, vm.SelectedSessionB!.SessionId);
        Assert.Equal("10.0 MB", vm.TotalAText);
        Assert.Equal("25.0 MB", vm.TotalBText);
        Assert.Equal("+15.0 MB", vm.DeltaTotalText);
        Assert.True(vm.IsTotalIncrease);
        Assert.False(vm.IsTotalDecrease);
    }

    [Fact]
    public void SwapSessionsCommand_NegatesDeltasAndSwapsTotals()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(1, 3600, 10_000_000, 0, "app:a", "Alpha"));
        repo.SeedSession(CreateReport(2, 3600, 25_000_000, 0, "app:a", "Alpha"));

        var vm = new CompareViewModel(repo);
        vm.Refresh();

        vm.SwapSessionsCommand.Execute(null);

        Assert.Equal(2, vm.SelectedSessionA!.SessionId);
        Assert.Equal(1, vm.SelectedSessionB!.SessionId);
        Assert.Equal("-15.0 MB", vm.DeltaTotalText);
        Assert.False(vm.IsTotalIncrease);
        Assert.True(vm.IsTotalDecrease);
    }

    [Fact]
    public void SearchAndSort_FilterAndOrderPerAppDeltaRows()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(new SessionReport(
            CreateRecord(1, 3600, 30_000_000, 0),
            [
                CreateApp("app:zeta", "Zeta", 20_000_000),
                CreateApp("app:alpha", "Alpha", 10_000_000),
            ],
            [],
            [],
            [],
            [],
            []));
        repo.SeedSession(new SessionReport(
            CreateRecord(2, 3600, 45_000_000, 0),
            [
                CreateApp("app:zeta", "Zeta", 22_000_000),
                CreateApp("app:alpha", "Alpha", 23_000_000),
            ],
            [],
            [],
            [],
            [],
            []));

        var vm = new CompareViewModel(repo);
        vm.Refresh();

        Assert.Equal("Alpha", vm.Apps[0].DisplayName);
        Assert.Equal("Zeta", vm.Apps[1].DisplayName);

        vm.SelectedSortMode = CompareAppSortMode.SessionA;
        Assert.Equal("Zeta", vm.Apps[0].DisplayName);

        vm.SearchText = "alp";
        Assert.Single(vm.Apps);
        Assert.Equal("Alpha", vm.Apps[0].DisplayName);
    }

    [Fact]
    public void SameSessionSelected_DisablesComparison()
    {
        var repo = new FakeSessionRepository();
        repo.SeedSession(CreateReport(1, 3600, 10_000_000, 0, "app:a", "Alpha"));
        repo.SeedSession(CreateReport(2, 3600, 20_000_000, 0, "app:a", "Alpha"));

        var vm = new CompareViewModel(repo);
        vm.Refresh();
        vm.SelectedSessionB = vm.SelectedSessionA;

        Assert.False(vm.HasComparison);
        Assert.Contains("different sessions", vm.EmptyStateMessage, StringComparison.OrdinalIgnoreCase);
    }

    private static SessionReport CreateReport(
        long id,
        int activeSeconds,
        long rx,
        long tx,
        string appKey,
        string displayName) =>
        new(
            CreateRecord(id, activeSeconds, rx, tx),
            [CreateApp(appKey, displayName, rx)],
            [],
            [],
            [],
            [],
            []);

    private static SessionRecord CreateRecord(long id, int activeSeconds, long rx, long tx) =>
        new(
            Id: id,
            StartedAtUtc: new DateTimeOffset(2026, 12, 20, 10, (int)id, 0, TimeSpan.Zero),
            EndedAtUtc: new DateTimeOffset(2026, 12, 20, 10, (int)id, 0, TimeSpan.Zero).AddSeconds(activeSeconds),
            ActiveSeconds: activeSeconds,
            AdapterMode: AdapterSelectionMode.AllInternetAdapters,
            AdapterId: null,
            AdapterName: "All Internet Adapters",
            AdapterKind: AdapterKind.Wifi,
            WasMetered: true,
            TotalRxBytes: rx,
            TotalTxBytes: tx,
            Status: SessionStatus.Completed,
            Note: string.Empty);

    private static AppTrafficSummary CreateApp(string appKey, string displayName, long rx) =>
        new(
            appKey,
            displayName,
            $"C:\\Apps\\{displayName}.exe",
            false,
            [],
            rx,
            0,
            0,
            0,
            rx,
            0,
            rx,
            0,
            0,
            0,
            1,
            10,
            false,
            []);
}
