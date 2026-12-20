using DataMeter.Core.Models;
using DataMeter.Core.Watchdog;

namespace DataMeter.Tests;

public sealed class WatchdogEvaluatorTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Guards_NullArguments_ThrowArgumentNullException()
    {
        var evaluator = new WatchdogEvaluator();

        Assert.Throws<ArgumentNullException>(() => evaluator.UpdateOptions(null!));
        Assert.Throws<ArgumentNullException>(() => evaluator.Evaluate(null!));
    }

    [Theory]
    [InlineData(SessionState.Idle)]
    [InlineData(SessionState.Paused)]
    [InlineData(SessionState.Stopped)]
    public void Evaluate_NonRunningState_ReturnsNoAlertsAndDoesNotAdvanceState(SessionState state)
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            BackgroundSpikeBytes: 1_000,
            SessionBudgetBytes: 1_000,
            BackgroundUploadBytesPerSecond: 100,
            BackgroundUploadSustainedSeconds: 1));

        var sample = MakeSample(1, "steam", "Steam", rxBytes: 5_000, txBytes: 5_000, isForeground: false);
        var snapshot = MakeTick(1, state, cumulativeRx: 5_000, cumulativeTx: 5_000, sample);

        var alerts = evaluator.Evaluate(snapshot);

        Assert.Empty(alerts);
    }

    [Fact]
    public void Evaluate_DuplicateOrOlderSecondOffset_Ignored()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            BackgroundSpikeBytes: 10_000,
            BackgroundSpikeWindowSeconds: 60,
            EnableSessionBudget: false,
            EnableBackgroundUpload: false));

        var sample1 = MakeSample(5, "steam", "Steam", rxBytes: 6_000, isForeground: false);
        Assert.Empty(evaluator.Evaluate(MakeTick(5, SessionState.Running, 6_000, 0, sample1)));

        // Re-sending second 5 or older second 4 must not double-count.
        var dupSample = MakeSample(5, "steam", "Steam", rxBytes: 6_000, isForeground: false);
        Assert.Empty(evaluator.Evaluate(MakeTick(5, SessionState.Running, 6_000, 0, dupSample)));
        var staleSample = MakeSample(4, "steam", "Steam", rxBytes: 6_000, isForeground: false);
        Assert.Empty(evaluator.Evaluate(MakeTick(4, SessionState.Running, 6_000, 0, staleSample)));
    }

    [Fact]
    public void BackgroundSpike_RespectsExactThresholdBoundary_AndIgnoresForegroundTraffic()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            BackgroundSpikeBytes: 10_000_000,
            BackgroundSpikeWindowSeconds: 60,
            EnableSessionBudget: false,
            EnableBackgroundUpload: false));

        var fgSample = MakeSample(1, "thorium", "Thorium", rxBytes: 15_000_000, isForeground: true);
        Assert.Empty(evaluator.Evaluate(MakeTick(1, SessionState.Running, 15_000_000, 0, fgSample)));

        var belowThreshold = MakeSample(2, "steam", "Steam", rxBytes: 9_999_999, isForeground: false);
        Assert.Empty(evaluator.Evaluate(MakeTick(2, SessionState.Running, 24_999_999, 0, belowThreshold)));

        var hitThreshold = MakeSample(3, "steam", "Steam", rxBytes: 1, isForeground: false);
        var alerts = evaluator.Evaluate(MakeTick(3, SessionState.Running, 25_000_000, 0, hitThreshold));

        var alert = Assert.Single(alerts);
        Assert.Equal(WatchdogRuleType.BackgroundAppSpike, alert.RuleType);
        Assert.Equal("steam", alert.AppKey);
        Assert.Equal("Steam", alert.DisplayName);
        Assert.Equal(3, alert.SecondOffset);
        Assert.Equal(10_000_000, alert.TriggerBytes);
        Assert.Equal("Background Spike: Steam", alert.Title);
        Assert.Equal("background_spike", alert.ToSessionAlertRecord().RuleType);
    }

    [Fact]
    public void BackgroundSpike_EvictsExpiredWindowEntries_BeforeThresholdCheck()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            BackgroundSpikeBytes: 10_000,
            BackgroundSpikeWindowSeconds: 10,
            EnableSessionBudget: false,
            EnableBackgroundUpload: false));

        // 6 KB at t=1 is outside the 10 s window once t=11 arrives (cutoff = 11 - 10 = 1).
        var first = MakeSample(1, "updater", "Windows Update", rxBytes: 6_000, isForeground: false);
        Assert.Empty(evaluator.Evaluate(MakeTick(1, SessionState.Running, 6_000, 0, first)));

        var second = MakeSample(11, "updater", "Windows Update", rxBytes: 6_000, isForeground: false);
        Assert.Empty(evaluator.Evaluate(MakeTick(11, SessionState.Running, 12_000, 0, second)));

        // Adding 4 KB at t=20 (still within [11..20]) hits 10 KB exactly.
        var third = MakeSample(20, "updater", "Windows Update", rxBytes: 4_000, isForeground: false);
        var alerts = evaluator.Evaluate(MakeTick(20, SessionState.Running, 16_000, 0, third));

        var alert = Assert.Single(alerts);
        Assert.Equal(10_000, alert.TriggerBytes);
        Assert.Equal(20, alert.SecondOffset);
    }

    [Fact]
    public void BackgroundSpike_RespectsPerAppCooldown_AndTracksAppsIndependently()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            BackgroundSpikeBytes: 10_000,
            BackgroundSpikeWindowSeconds: 60,
            BackgroundSpikeCooldownSeconds: 30,
            EnableSessionBudget: false,
            EnableBackgroundUpload: false));

        var steam1 = MakeSample(10, "steam", "Steam", rxBytes: 12_000, isForeground: false);
        Assert.Single(evaluator.Evaluate(MakeTick(10, SessionState.Running, 12_000, 0, steam1)));

        // Another app fires immediately without being blocked by Steam's cooldown.
        var epic1 = MakeSample(11, "epic", "Epic Games", rxBytes: 12_000, isForeground: false);
        var epicAlert = Assert.Single(evaluator.Evaluate(MakeTick(11, SessionState.Running, 24_000, 0, epic1)));
        Assert.Equal("epic", epicAlert.AppKey);

        // Steam at t=39 (delta=29 < 30) is suppressed.
        var steamSuppressed = MakeSample(39, "steam", "Steam", rxBytes: 12_000, isForeground: false);
        Assert.Empty(evaluator.Evaluate(MakeTick(39, SessionState.Running, 36_000, 0, steamSuppressed)));

        // Steam at t=40 (delta=30 == cooldown) fires again.
        var steamAllowed = MakeSample(40, "steam", "Steam", rxBytes: 12_000, isForeground: false);
        var repeat = Assert.Single(evaluator.Evaluate(MakeTick(40, SessionState.Running, 48_000, 0, steamAllowed)));
        Assert.Equal("steam", repeat.AppKey);
        Assert.Equal(40, repeat.SecondOffset);
    }

    [Fact]
    public void SessionBudget_FiresWarningOnceAt80Percent_AndExceededOnceAt100Percent()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            EnableBackgroundSpike: false,
            EnableSessionBudget: true,
            SessionBudgetBytes: 1_000,
            EnableSessionBudgetWarning: true,
            SessionBudgetWarningRatio: 0.80,
            EnableBackgroundUpload: false));

        // 799 B: below 80%.
        Assert.Empty(evaluator.Evaluate(MakeTick(1, SessionState.Running, 799, 0)));

        // 800 B: exact 80% warning fires once.
        var warning = Assert.Single(evaluator.Evaluate(MakeTick(2, SessionState.Running, 800, 0)));
        Assert.Equal(WatchdogRuleType.SessionBudgetWarning, warning.RuleType);
        Assert.Equal(800, warning.TriggerBytes);
        Assert.Equal("budget_warning", warning.ToSessionAlertRecord().RuleType);

        // 900 B and 999 B: warning does not repeat.
        Assert.Empty(evaluator.Evaluate(MakeTick(3, SessionState.Running, 900, 0)));
        Assert.Empty(evaluator.Evaluate(MakeTick(4, SessionState.Running, 999, 0)));

        // 1,000 B: exact 100% fires once.
        var exceeded = Assert.Single(evaluator.Evaluate(MakeTick(5, SessionState.Running, 600, 400)));
        Assert.Equal(WatchdogRuleType.SessionBudgetExceeded, exceeded.RuleType);
        Assert.Equal(1_000, exceeded.TriggerBytes);
        Assert.Equal("budget_exceeded", exceeded.ToSessionAlertRecord().RuleType);

        // 1,500 B: exceeded does not repeat.
        Assert.Empty(evaluator.Evaluate(MakeTick(6, SessionState.Running, 1_100, 400)));
    }

    [Fact]
    public void SessionBudget_JumpDirectlyTo100Percent_EmitsOnlyExceeded()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            EnableBackgroundSpike: false,
            EnableSessionBudget: true,
            SessionBudgetBytes: 1_000,
            EnableSessionBudgetWarning: true,
            SessionBudgetWarningRatio: 0.80,
            EnableBackgroundUpload: false));

        var alerts = evaluator.Evaluate(MakeTick(1, SessionState.Running, 1_200, 0));

        var alert = Assert.Single(alerts);
        Assert.Equal(WatchdogRuleType.SessionBudgetExceeded, alert.RuleType);
        Assert.Equal(1_200, alert.TriggerBytes);
    }

    [Fact]
    public void SessionBudget_WarningDisabled_StillFiresExceeded()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            EnableBackgroundSpike: false,
            EnableSessionBudget: true,
            SessionBudgetBytes: 1_000,
            EnableSessionBudgetWarning: false,
            EnableBackgroundUpload: false));

        Assert.Empty(evaluator.Evaluate(MakeTick(1, SessionState.Running, 850, 0)));
        var exceeded = Assert.Single(evaluator.Evaluate(MakeTick(2, SessionState.Running, 1_000, 0)));
        Assert.Equal(WatchdogRuleType.SessionBudgetExceeded, exceeded.RuleType);
    }

    [Fact]
    public void BackgroundUpload_SustainedStreakFiresAtExactDuration_AndResetsOnGapOrForeground()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            EnableBackgroundSpike: false,
            EnableSessionBudget: false,
            EnableBackgroundUpload: true,
            BackgroundUploadBytesPerSecond: 100_000,
            BackgroundUploadSustainedSeconds: 3,
            BackgroundUploadCooldownSeconds: 10));

        // 2 seconds at threshold (sustained - 1): no alert.
        Assert.Empty(evaluator.Evaluate(MakeTick(1, SessionState.Running, 0, 100_000, MakeSample(1, "dosvc", "Delivery Optimization", txBytes: 100_000, isForeground: false))));
        Assert.Empty(evaluator.Evaluate(MakeTick(2, SessionState.Running, 0, 200_000, MakeSample(2, "dosvc", "Delivery Optimization", txBytes: 100_000, isForeground: false))));

        // Tick 3 drops below threshold -> resets streak.
        Assert.Empty(evaluator.Evaluate(MakeTick(3, SessionState.Running, 0, 299_999, MakeSample(3, "dosvc", "Delivery Optimization", txBytes: 99_999, isForeground: false))));

        // New streak: ticks 4 and 5 qualify, tick 6 switches to foreground -> resets streak.
        Assert.Empty(evaluator.Evaluate(MakeTick(4, SessionState.Running, 0, 400_000, MakeSample(4, "dosvc", "Delivery Optimization", txBytes: 100_000, isForeground: false))));
        Assert.Empty(evaluator.Evaluate(MakeTick(5, SessionState.Running, 0, 500_000, MakeSample(5, "dosvc", "Delivery Optimization", txBytes: 100_000, isForeground: false))));
        Assert.Empty(evaluator.Evaluate(MakeTick(6, SessionState.Running, 0, 600_000, MakeSample(6, "dosvc", "Delivery Optimization", txBytes: 100_000, isForeground: true))));

        // Complete 3-second streak: ticks 7, 8, 9.
        Assert.Empty(evaluator.Evaluate(MakeTick(7, SessionState.Running, 0, 720_000, MakeSample(7, "dosvc", "Delivery Optimization", txBytes: 120_000, isForeground: false))));
        Assert.Empty(evaluator.Evaluate(MakeTick(8, SessionState.Running, 0, 840_000, MakeSample(8, "dosvc", "Delivery Optimization", txBytes: 120_000, isForeground: false))));
        var alert = Assert.Single(evaluator.Evaluate(MakeTick(9, SessionState.Running, 0, 960_000, MakeSample(9, "dosvc", "Delivery Optimization", txBytes: 120_000, isForeground: false))));

        Assert.Equal(WatchdogRuleType.BackgroundUploadPingKiller, alert.RuleType);
        Assert.Equal("dosvc", alert.AppKey);
        Assert.Equal(360_000, alert.TriggerBytes);
        Assert.Equal("Background Upload: Delivery Optimization", alert.Title);
        Assert.Equal("background_upload", alert.ToSessionAlertRecord().RuleType);

        // Cooldown suppresses tick 18 (delta=9 < 10) and allows tick 19 (delta=10 == cooldown).
        Assert.Empty(evaluator.Evaluate(MakeTick(10, SessionState.Running, 0, 1_080_000, MakeSample(10, "dosvc", "Delivery Optimization", txBytes: 120_000, isForeground: false))));
        Assert.Empty(evaluator.Evaluate(MakeTick(18, SessionState.Running, 0, 1_200_000, MakeSample(18, "dosvc", "Delivery Optimization", txBytes: 120_000, isForeground: false))));
        var repeat = Assert.Single(evaluator.Evaluate(MakeTick(19, SessionState.Running, 0, 1_320_000, MakeSample(19, "dosvc", "Delivery Optimization", txBytes: 120_000, isForeground: false))));
        Assert.Equal(19, repeat.SecondOffset);
    }

    [Fact]
    public void Reset_ClearsBudgetFlagsWindowsAndCooldowns()
    {
        var evaluator = new WatchdogEvaluator(new WatchdogOptions(
            BackgroundSpikeBytes: 1_000,
            BackgroundSpikeWindowSeconds: 60,
            BackgroundSpikeCooldownSeconds: 180,
            SessionBudgetBytes: 1_000,
            EnableBackgroundUpload: false));

        var sample = MakeSample(1, "steam", "Steam", rxBytes: 1_000, isForeground: false);
        Assert.Equal(2, evaluator.Evaluate(MakeTick(1, SessionState.Running, 1_000, 0, sample)).Count);
        Assert.Empty(evaluator.Evaluate(MakeTick(2, SessionState.Running, 2_000, 0, MakeSample(2, "steam", "Steam", rxBytes: 1_000, isForeground: false))));

        evaluator.Reset();

        var afterReset = evaluator.Evaluate(MakeTick(1, SessionState.Running, 1_000, 0, sample));
        Assert.Equal(2, afterReset.Count);
    }

    private static AppSecondSample MakeSample(
        int secondOffset,
        string appKey,
        string displayName,
        long rxBytes = 0,
        long txBytes = 0,
        bool isForeground = false) =>
        new(
            secondOffset,
            appKey,
            displayName,
            IsService: false,
            TcpRxBytes: rxBytes,
            TcpTxBytes: txBytes,
            UdpRxBytes: 0,
            UdpTxBytes: 0,
            IsForeground: isForeground,
            ForegroundWindowTitle: isForeground ? displayName : null,
            Domains: []);

    private static SecondTickSnapshot MakeTick(
        int secondOffset,
        SessionState state,
        long cumulativeRx,
        long cumulativeTx,
        params AppSecondSample[] samples) =>
        new(
            secondOffset,
            BaseTime.AddSeconds(secondOffset),
            state,
            TickRxBytes: samples.Sum(s => s.RxBytes),
            TickTxBytes: samples.Sum(s => s.TxBytes),
            CumulativeRxBytes: cumulativeRx,
            CumulativeTxBytes: cumulativeTx,
            DroppedEventCount: 0,
            Apps: [],
            AppSamples: samples);
}
