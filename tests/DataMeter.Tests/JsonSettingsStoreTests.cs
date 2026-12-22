using System.IO;
using DataMeter.Core.Models;
using DataMeter.Storage;
using Xunit;

namespace DataMeter.Tests;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _tempDir;

    public JsonSettingsStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"datameter-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenFileDoesNotExist_ReturnsDefaultsWithoutCorruptionFlag()
    {
        var store = new JsonSettingsStore(Path.Combine(_tempDir, "missing.json"));

        var loaded = store.Load();

        Assert.Equal(AppSettings.Default.Sanitize(), loaded);
        Assert.False(store.LastLoadRecoveredFromCorruption);
    }

    [Fact]
    public void SaveThenLoad_RoundTripsAllSettingsFields()
    {
        var path = Path.Combine(_tempDir, "nested", "settings.json");
        var store = new JsonSettingsStore(path);
        var settings = new AppSettings(
            DefaultAdapterMode: AdapterSelectionMode.SpecificAdapter,
            DefaultAdapterId: "{abc-123}",
            ExcludePrivateLan: false,
            UnitMode: ByteUnitMode.Binary,
            Watchdog: new WatchdogOptions(
                EnableBackgroundSpike: false,
                BackgroundSpikeBytes: 25_000_000,
                BackgroundSpikeWindowSeconds: 90,
                BackgroundSpikeCooldownSeconds: 300,
                EnableSessionBudget: true,
                SessionBudgetBytes: 500_000_000,
                EnableSessionBudgetWarning: false,
                SessionBudgetWarningRatio: 0.75,
                EnableBackgroundUpload: true,
                BackgroundUploadBytesPerSecond: 200_000,
                BackgroundUploadSustainedSeconds: 15,
                BackgroundUploadCooldownSeconds: 240,
                UnitMode: ByteUnitMode.Binary),
            EnableToastNotifications: false,
            EnableAudioChime: true,
            WindowTitlePrivacy: WindowTitlePrivacyMode.RedactBrowserTitles,
            MinimizeToTray: false,
            CloseToTray: true);

        store.Save(settings);
        var reloaded = store.Load();

        Assert.True(File.Exists(path));
        Assert.False(store.LastLoadRecoveredFromCorruption);
        Assert.Equal(settings.Sanitize(), reloaded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("null")]
    [InlineData("{not valid json")]
    public void Load_CorruptOrEmptyJson_RecoversToDefaultsAndFlagsCorruption(string rawContent)
    {
        var path = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(path, rawContent);
        var store = new JsonSettingsStore(path);

        var loaded = store.Load();

        Assert.Equal(AppSettings.Default.Sanitize(), loaded);
        Assert.True(store.LastLoadRecoveredFromCorruption);
    }

    [Fact]
    public void Load_OutOfRangeValues_SanitizesToSafeBounds()
    {
        var path = Path.Combine(_tempDir, "bounds.json");
        File.WriteAllText(path, """
            {
              "defaultAdapterMode": "specificAdapter",
              "defaultAdapterId": "   ",
              "unitMode": "binary",
              "watchdog": {
                "backgroundSpikeBytes": 50,
                "backgroundSpikeWindowSeconds": 1,
                "backgroundSpikeCooldownSeconds": 0,
                "sessionBudgetBytes": -100,
                "sessionBudgetWarningRatio": 2.5,
                "backgroundUploadBytesPerSecond": 5,
                "backgroundUploadSustainedSeconds": 0,
                "backgroundUploadCooldownSeconds": -5
              }
            }
            """);
        var store = new JsonSettingsStore(path);

        var loaded = store.Load();

        Assert.False(store.LastLoadRecoveredFromCorruption);
        Assert.Equal(AdapterSelectionMode.AllInternetAdapters, loaded.DefaultAdapterMode);
        Assert.Null(loaded.DefaultAdapterId);
        Assert.Equal(ByteUnitMode.Binary, loaded.UnitMode);
        Assert.Equal(AppSettings.MinBackgroundSpikeBytes, loaded.EffectiveWatchdog.BackgroundSpikeBytes);
        Assert.Equal(AppSettings.MinBackgroundSpikeWindowSeconds, loaded.EffectiveWatchdog.BackgroundSpikeWindowSeconds);
        Assert.Equal(AppSettings.MinBackgroundSpikeCooldownSeconds, loaded.EffectiveWatchdog.BackgroundSpikeCooldownSeconds);
        Assert.Equal(AppSettings.MinSessionBudgetBytes, loaded.EffectiveWatchdog.SessionBudgetBytes);
        Assert.Equal(AppSettings.MaxBudgetWarningRatio, loaded.EffectiveWatchdog.SessionBudgetWarningRatio);
        Assert.Equal(AppSettings.MinBackgroundUploadBytesPerSecond, loaded.EffectiveWatchdog.BackgroundUploadBytesPerSecond);
        Assert.Equal(AppSettings.MinBackgroundUploadSustainedSeconds, loaded.EffectiveWatchdog.BackgroundUploadSustainedSeconds);
        Assert.Equal(AppSettings.MinBackgroundUploadCooldownSeconds, loaded.EffectiveWatchdog.BackgroundUploadCooldownSeconds);
        Assert.Equal(ByteUnitMode.Binary, loaded.EffectiveWatchdog.UnitMode);
    }

    [Fact]
    public void Save_DoesNotSerializeComputedEffectiveWatchdogProperty()
    {
        var path = Path.Combine(_tempDir, "clean.json");
        var store = new JsonSettingsStore(path);

        store.Save(AppSettings.Default);
        var json = File.ReadAllText(path);

        Assert.Contains("\"watchdog\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"effectiveWatchdog\"", json, StringComparison.Ordinal);
    }
}
