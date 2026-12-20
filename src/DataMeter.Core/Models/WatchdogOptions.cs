namespace DataMeter.Core.Models;

public sealed record WatchdogOptions(
    bool EnableBackgroundSpike = true,
    long BackgroundSpikeBytes = 10_000_000,
    int BackgroundSpikeWindowSeconds = 60,
    int BackgroundSpikeCooldownSeconds = 180,
    bool EnableSessionBudget = true,
    long SessionBudgetBytes = 250_000_000,
    bool EnableSessionBudgetWarning = true,
    double SessionBudgetWarningRatio = 0.80,
    bool EnableBackgroundUpload = true,
    long BackgroundUploadBytesPerSecond = 100_000,
    int BackgroundUploadSustainedSeconds = 10,
    int BackgroundUploadCooldownSeconds = 180,
    ByteUnitMode UnitMode = ByteUnitMode.Decimal)
{
    public static WatchdogOptions Default { get; } = new();
}
