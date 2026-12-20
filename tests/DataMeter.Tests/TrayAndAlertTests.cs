using DataMeter.App.Tray;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class TrayAndAlertTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(SessionState.Idle, false, TrayState.Idle)]
    [InlineData(SessionState.Stopped, false, TrayState.Idle)]
    [InlineData(SessionState.Paused, false, TrayState.Paused)]
    [InlineData(SessionState.Running, false, TrayState.Logging)]
    [InlineData(SessionState.Running, true, TrayState.Alert)]
    [InlineData(SessionState.Paused, true, TrayState.Alert)]
    [InlineData(SessionState.Idle, true, TrayState.Alert)]
    public void TrayStatusFormatter_ResolveState_MatchesExpectedPriority(
        SessionState sessionState,
        bool hasUnreadAlert,
        TrayState expected)
    {
        var actual = TrayStatusFormatter.ResolveState(sessionState, hasUnreadAlert);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(TrayState.Idle, 0, 0, 0, "DataMeter — Ready")]
    [InlineData(TrayState.Paused, 5_000, 2_000, 12_500_000, "DataMeter — Paused · Total 12.5 MB")]
    [InlineData(TrayState.Logging, 120_000, 30_000, 25_000_000, "DataMeter — Logging · ↓ 120.0 KB/s · ↑ 30.0 KB/s · Total 25.0 MB")]
    [InlineData(TrayState.Alert, 2_500_000, 500_000, 100_000_000, "DataMeter — Alert! · ↓ 2.50 MB/s · ↑ 500.0 KB/s · Total 100.0 MB")]
    public void TrayStatusFormatter_FormatTooltip_FormatsAllStatesAndRespectsLengthLimit(
        TrayState state,
        long rxRate,
        long txRate,
        long totalBytes,
        string expected)
    {
        var tooltip = TrayStatusFormatter.FormatTooltip(state, rxRate, txRate, totalBytes);

        Assert.Equal(expected, tooltip);
        Assert.True(tooltip.Length <= TrayStatusFormatter.MaxTooltipLength);
    }

    [Fact]
    public void TrayStatusFormatter_FormatTooltip_CapsAt127Characters()
    {
        var tooltip = TrayStatusFormatter.FormatTooltip(
            TrayState.Alert,
            long.MaxValue / 4,
            long.MaxValue / 4,
            long.MaxValue / 2);

        Assert.True(tooltip.Length <= TrayStatusFormatter.MaxTooltipLength);
    }

    [Theory]
    [InlineData(WatchdogRuleType.SessionBudgetWarning, false)]
    [InlineData(WatchdogRuleType.SessionBudgetExceeded, true)]
    [InlineData(WatchdogRuleType.BackgroundAppSpike, true)]
    [InlineData(WatchdogRuleType.BackgroundUploadPingKiller, true)]
    public void AlertNotifier_Notify_SetsWarningFlagAndDispatchesEvent(
        WatchdogRuleType ruleType,
        bool expectedIsWarning)
    {
        var toastSpy = new ToastNotifierSpy();
        var chimeSpy = new AudioChimeSpy();
        var notifier = new AlertNotifier(toastSpy, chimeSpy);
        AlertEvent? dispatched = null;
        notifier.AlertDispatched += a => dispatched = a;

        var alert = new AlertEvent(10, ruleType, "steam", "Steam", "Test Title", "Test Message", 5_000_000, BaseTime);
        notifier.Notify(alert);

        var toast = Assert.Single(toastSpy.Toasts);
        Assert.Equal("Test Title", toast.Title);
        Assert.Equal("Test Message", toast.Message);
        Assert.Equal(expectedIsWarning, toast.IsWarning);
        Assert.Equal(1, chimeSpy.PlayCount);
        Assert.Equal(alert, dispatched);
    }

    [Fact]
    public void AlertNotifier_RespectsChannelToggles()
    {
        var toastSpy = new ToastNotifierSpy();
        var chimeSpy = new AudioChimeSpy();
        var notifier = new AlertNotifier(toastSpy, chimeSpy)
        {
            ToastsEnabled = false,
            AudioChimeEnabled = true,
        };
        var alert = new AlertEvent(5, WatchdogRuleType.BackgroundAppSpike, "steam", "Steam", "Spike", "Used 10 MB", 10_000_000, BaseTime);

        notifier.Notify(alert);
        Assert.Empty(toastSpy.Toasts);
        Assert.Equal(1, chimeSpy.PlayCount);

        notifier.ToastsEnabled = true;
        notifier.AudioChimeEnabled = false;
        notifier.Notify(alert);
        Assert.Single(toastSpy.Toasts);
        Assert.Equal(1, chimeSpy.PlayCount);

        notifier.ToastsEnabled = false;
        notifier.AudioChimeEnabled = false;
        notifier.Notify(alert);
        Assert.Single(toastSpy.Toasts);
        Assert.Equal(1, chimeSpy.PlayCount);
    }

    [Fact]
    public void GamingModeController_TransitionsAreIdempotentAndRaiseEventsOnce()
    {
        var controller = new GamingModeController();
        var enteredCount = 0;
        var exitedCount = 0;
        controller.EnteredGamingMode += () => enteredCount++;
        controller.ExitedGamingMode += () => exitedCount++;

        Assert.False(controller.IsGamingModeActive);

        controller.ExitGamingMode();
        Assert.Equal(0, exitedCount);

        controller.EnterGamingMode();
        controller.EnterGamingMode();
        Assert.True(controller.IsGamingModeActive);
        Assert.Equal(1, enteredCount);

        controller.ExitGamingMode();
        controller.ExitGamingMode();
        Assert.False(controller.IsGamingModeActive);
        Assert.Equal(1, exitedCount);
    }

    [Theory]
    [InlineData(TrayState.Idle)]
    [InlineData(TrayState.Logging)]
    [InlineData(TrayState.Paused)]
    [InlineData(TrayState.Alert)]
    public void TrayIconFactory_GetIcon_ReturnsCached32x32IconForEachState(TrayState state)
    {
        var icon = TrayIconFactory.GetIcon(state);
        var cached = TrayIconFactory.GetIcon(state);

        Assert.Equal(32, icon.Width);
        Assert.Equal(32, icon.Height);
        Assert.Same(icon, cached);
    }

    [Fact]
    public void TrayIconFactory_CreateIconCopy_DisposingCopyDoesNotAffectSubsequentCopies()
    {
        using (var first = TrayIconFactory.CreateIconCopy(TrayState.Alert))
        {
            Assert.NotEqual(IntPtr.Zero, first.Handle);
            Assert.Equal(32, first.Width);
        }

        using var second = TrayIconFactory.CreateIconCopy(TrayState.Alert);
        Assert.NotEqual(IntPtr.Zero, second.Handle);
        Assert.Equal(32, second.Width);
    }

    private sealed class ToastNotifierSpy : IToastNotifier
    {
        public List<(string Title, string Message, bool IsWarning)> Toasts { get; } = [];

        public void ShowToast(string title, string message, bool isWarning) =>
            Toasts.Add((title, message, isWarning));
    }

    private sealed class AudioChimeSpy : IAudioChimePlayer
    {
        public int PlayCount { get; private set; }

        public void PlayAlertChime() => PlayCount++;
    }
}
