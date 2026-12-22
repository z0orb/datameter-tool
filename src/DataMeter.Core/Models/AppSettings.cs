using System.Text.Json.Serialization;

namespace DataMeter.Core.Models;

public sealed record AppSettings(
    AdapterSelectionMode DefaultAdapterMode = AdapterSelectionMode.AllInternetAdapters,
    string? DefaultAdapterId = null,
    bool ExcludePrivateLan = true,
    ByteUnitMode UnitMode = ByteUnitMode.Decimal,
    WatchdogOptions? Watchdog = null,
    bool EnableToastNotifications = true,
    bool EnableAudioChime = true,
    WindowTitlePrivacyMode WindowTitlePrivacy = WindowTitlePrivacyMode.Full,
    bool MinimizeToTray = true,
    bool CloseToTray = true)
{
    public const long MinBackgroundSpikeBytes = 1_000_000;
    public const int MinBackgroundSpikeWindowSeconds = 5;
    public const int MinBackgroundSpikeCooldownSeconds = 10;
    public const long MinSessionBudgetBytes = 1_000_000;
    public const double MinBudgetWarningRatio = 0.10;
    public const double MaxBudgetWarningRatio = 0.99;
    public const long MinBackgroundUploadBytesPerSecond = 1_000;
    public const int MinBackgroundUploadSustainedSeconds = 1;
    public const int MinBackgroundUploadCooldownSeconds = 10;

    public static AppSettings Default { get; } = new(Watchdog: WatchdogOptions.Default);

    [JsonIgnore]
    public WatchdogOptions EffectiveWatchdog => Watchdog ?? WatchdogOptions.Default;

    public AppSettings Sanitize()
    {
        var adapterMode = Enum.IsDefined(DefaultAdapterMode)
            ? DefaultAdapterMode
            : AdapterSelectionMode.AllInternetAdapters;
        var adapterId = adapterMode == AdapterSelectionMode.SpecificAdapter && !string.IsNullOrWhiteSpace(DefaultAdapterId)
            ? DefaultAdapterId.Trim()
            : null;
        if (adapterMode == AdapterSelectionMode.SpecificAdapter && adapterId is null)
        {
            adapterMode = AdapterSelectionMode.AllInternetAdapters;
        }

        var unitMode = Enum.IsDefined(UnitMode)
            ? UnitMode
            : ByteUnitMode.Decimal;

        var privacyMode = Enum.IsDefined(WindowTitlePrivacy)
            ? WindowTitlePrivacy
            : WindowTitlePrivacyMode.Full;

        var rawWatchdog = Watchdog ?? WatchdogOptions.Default;
        var warningRatio = double.IsFinite(rawWatchdog.SessionBudgetWarningRatio)
            ? Math.Clamp(rawWatchdog.SessionBudgetWarningRatio, MinBudgetWarningRatio, MaxBudgetWarningRatio)
            : WatchdogOptions.Default.SessionBudgetWarningRatio;

        var sanitizedWatchdog = rawWatchdog with
        {
            BackgroundSpikeBytes = Math.Max(MinBackgroundSpikeBytes, rawWatchdog.BackgroundSpikeBytes),
            BackgroundSpikeWindowSeconds = Math.Max(MinBackgroundSpikeWindowSeconds, rawWatchdog.BackgroundSpikeWindowSeconds),
            BackgroundSpikeCooldownSeconds = Math.Max(MinBackgroundSpikeCooldownSeconds, rawWatchdog.BackgroundSpikeCooldownSeconds),
            SessionBudgetBytes = Math.Max(MinSessionBudgetBytes, rawWatchdog.SessionBudgetBytes),
            SessionBudgetWarningRatio = warningRatio,
            BackgroundUploadBytesPerSecond = Math.Max(MinBackgroundUploadBytesPerSecond, rawWatchdog.BackgroundUploadBytesPerSecond),
            BackgroundUploadSustainedSeconds = Math.Max(MinBackgroundUploadSustainedSeconds, rawWatchdog.BackgroundUploadSustainedSeconds),
            BackgroundUploadCooldownSeconds = Math.Max(MinBackgroundUploadCooldownSeconds, rawWatchdog.BackgroundUploadCooldownSeconds),
            UnitMode = unitMode,
        };

        return this with
        {
            DefaultAdapterMode = adapterMode,
            DefaultAdapterId = adapterId,
            UnitMode = unitMode,
            Watchdog = sanitizedWatchdog,
            WindowTitlePrivacy = privacyMode,
        };
    }
}
