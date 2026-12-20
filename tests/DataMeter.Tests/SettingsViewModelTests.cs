using DataMeter.App.ViewModels;
using DataMeter.Core.Models;
using DataMeter.Tests.TestDoubles;
using Xunit;

namespace DataMeter.Tests;

public sealed class SettingsViewModelTests
{
    [Fact]
    public void SaveSettingsCommand_PersistsSanitizedSettingsAndInvokesCallback()
    {
        var store = new InMemorySettingsStore();
        var repo = new SessionRepositorySpy();
        var adapterMonitor = new FakeAdapterMonitor([]);
        var confirm = new StubConfirmationDialogService();

        AppSettings? applied = null;
        var vm = new SettingsViewModel(store, repo, adapterMonitor, confirm, s => applied = s);

        vm.SelectedUnitMode = ByteUnitMode.Binary;
        vm.ExcludePrivateLan = false;
        vm.BackgroundSpikeMb = 0.1; // Below min (1 MB), must sanitize to 1 MB.
        vm.SessionBudgetWarningPercent = 150; // Above max (99%), must sanitize to 99%.
        vm.SelectedPrivacyMode = WindowTitlePrivacyMode.AppNameOnly;
        vm.MinimizeToTray = false;
        vm.CloseToTray = false;

        vm.SaveSettingsCommand.Execute(null);

        Assert.Equal(1, store.SaveCalls);
        Assert.NotNull(store.LastSavedSettings);
        Assert.NotNull(applied);
        Assert.Equal(ByteUnitMode.Binary, applied!.UnitMode);
        Assert.False(applied.ExcludePrivateLan);
        Assert.Equal(AppSettings.MinBackgroundSpikeBytes, applied.EffectiveWatchdog.BackgroundSpikeBytes);
        Assert.Equal(AppSettings.MaxBudgetWarningRatio, applied.EffectiveWatchdog.SessionBudgetWarningRatio, precision: 6);
        Assert.Equal(WindowTitlePrivacyMode.AppNameOnly, applied.WindowTitlePrivacy);
        Assert.False(applied.MinimizeToTray);
        Assert.False(applied.CloseToTray);
        Assert.Equal("Settings saved.", vm.FeedbackText);
    }

    [Fact]
    public void ResetDefaultsCommand_RestoresDefaultValues()
    {
        var store = new InMemorySettingsStore
        {
            StoredSettings = AppSettings.Default with
            {
                UnitMode = ByteUnitMode.Binary,
                ExcludePrivateLan = false,
                CloseToTray = false,
            },
        };
        var vm = new SettingsViewModel(store, new SessionRepositorySpy(), new FakeAdapterMonitor([]), new StubConfirmationDialogService());

        Assert.Equal(ByteUnitMode.Binary, vm.SelectedUnitMode);

        vm.ResetDefaultsCommand.Execute(null);

        Assert.Equal(ByteUnitMode.Decimal, vm.SelectedUnitMode);
        Assert.True(vm.ExcludePrivateLan);
        Assert.True(vm.CloseToTray);
        Assert.Equal("Defaults restored. Click Save Settings to apply.", vm.FeedbackText);
    }

    [Fact]
    public void ClearHistoryCommand_RespectsConfirmationAndVacuumsWhenConfirmed()
    {
        var repo = new SessionRepositorySpy { DatabaseSizeBytes = 12_345 };
        var confirm = new StubConfirmationDialogService { ResultToReturn = false };
        var vm = new SettingsViewModel(new InMemorySettingsStore(), repo, new FakeAdapterMonitor([]), confirm);

        vm.ClearHistoryCommand.Execute(null);
        Assert.Equal(0, repo.DeleteAllSessionsCalls);
        Assert.Equal(0, repo.VacuumCalls);

        confirm.ResultToReturn = true;
        vm.ClearHistoryCommand.Execute(null);
        Assert.Equal(1, repo.DeleteAllSessionsCalls);
        Assert.Equal(1, repo.VacuumCalls);
        Assert.Equal("All session history cleared.", vm.FeedbackText);
    }

    [Fact]
    public void VacuumDatabaseCommand_CallsVacuumAndUpdatesFeedback()
    {
        var repo = new SessionRepositorySpy();
        var vm = new SettingsViewModel(new InMemorySettingsStore(), repo, new FakeAdapterMonitor([]), new StubConfirmationDialogService());

        vm.VacuumDatabaseCommand.Execute(null);

        Assert.Equal(1, repo.VacuumCalls);
        Assert.Equal("Database vacuumed.", vm.FeedbackText);
    }
}
