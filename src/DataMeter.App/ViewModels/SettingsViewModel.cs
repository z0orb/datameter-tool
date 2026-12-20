using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.App.Services;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public sealed class UnitModeOption(ByteUnitMode value, string label)
{
    public ByteUnitMode Value { get; } = value;
    public string Label { get; } = label;
    public override string ToString() => Label;
}

public sealed class PrivacyModeOption(WindowTitlePrivacyMode value, string label)
{
    public WindowTitlePrivacyMode Value { get; } = value;
    public string Label { get; } = label;
    public override string ToString() => Label;
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private const long BytesPerDecimalMb = 1_000_000;
    private const long BytesPerDecimalKb = 1_000;

    private readonly ISettingsStore _settingsStore;
    private readonly ISessionRepository _repository;
    private readonly IAdapterMonitor _adapterMonitor;
    private readonly IConfirmationDialogService _confirmationService;
    private readonly Action<AppSettings>? _onSettingsApplied;

    public SettingsViewModel(
        ISettingsStore settingsStore,
        ISessionRepository repository,
        IAdapterMonitor adapterMonitor,
        IConfirmationDialogService confirmationService,
        Action<AppSettings>? onSettingsApplied = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(adapterMonitor);
        ArgumentNullException.ThrowIfNull(confirmationService);

        _settingsStore = settingsStore;
        _repository = repository;
        _adapterMonitor = adapterMonitor;
        _confirmationService = confirmationService;
        _onSettingsApplied = onSettingsApplied;

        UnitModeOptions =
        [
            new(ByteUnitMode.Decimal, "Decimal MB (1,000,000 B — ISP / carrier standard)"),
            new(ByteUnitMode.Binary, "Binary MiB (1,048,576 B)"),
        ];

        PrivacyModeOptions =
        [
            new(WindowTitlePrivacyMode.Full, "Full sanitized titles"),
            new(WindowTitlePrivacyMode.RedactBrowserTitles, "Redact browser window titles"),
            new(WindowTitlePrivacyMode.AppNameOnly, "App name only (no window titles)"),
        ];

        SettingsFilePath = _settingsStore.SettingsPath;
        RebuildAdapterOptions();
        LoadFromSettings(_settingsStore.Load());
        HasCorruptionNotice = _settingsStore.LastLoadRecoveredFromCorruption;
        RefreshStorageInfo();
    }

    public ObservableCollection<AdapterOptionViewModel> AdapterOptions { get; } = [];
    public IReadOnlyList<UnitModeOption> UnitModeOptions { get; }
    public IReadOnlyList<PrivacyModeOption> PrivacyModeOptions { get; }

    public string SettingsFilePath { get; }
    public string AboutVersionText => $"DataMeter v{typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "0.1.0"} · MIT License";
    public string ThirdPartyLicensesText =>
        "MIT-licensed runtime dependencies: .NET 10 WPF, ScottPlot 5, TraceEvent, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Microsoft.Data.Sqlite, H.NotifyIcon.Wpf.";

    [ObservableProperty]
    private AdapterOptionViewModel? _selectedDefaultAdapter;

    [ObservableProperty]
    private bool _excludePrivateLan = true;

    [ObservableProperty]
    private ByteUnitMode _selectedUnitMode = ByteUnitMode.Decimal;

    [ObservableProperty]
    private bool _enableBackgroundSpike = true;

    [ObservableProperty]
    private double _backgroundSpikeMb = 10;

    [ObservableProperty]
    private int _backgroundSpikeWindowSeconds = 60;

    [ObservableProperty]
    private int _backgroundSpikeCooldownSeconds = 180;

    [ObservableProperty]
    private bool _enableSessionBudget = true;

    [ObservableProperty]
    private double _sessionBudgetMb = 250;

    [ObservableProperty]
    private bool _enableSessionBudgetWarning = true;

    [ObservableProperty]
    private int _sessionBudgetWarningPercent = 80;

    [ObservableProperty]
    private bool _enableBackgroundUpload = true;

    [ObservableProperty]
    private double _backgroundUploadKbPerSecond = 100;

    [ObservableProperty]
    private int _backgroundUploadSustainedSeconds = 10;

    [ObservableProperty]
    private int _backgroundUploadCooldownSeconds = 180;

    [ObservableProperty]
    private bool _enableToastNotifications = true;

    [ObservableProperty]
    private bool _enableAudioChime = true;

    [ObservableProperty]
    private WindowTitlePrivacyMode _selectedPrivacyMode = WindowTitlePrivacyMode.Full;

    [ObservableProperty]
    private bool _minimizeToTray = true;

    [ObservableProperty]
    private bool _closeToTray = true;

    [ObservableProperty]
    private string _databaseSizeText = "0 B";

    [ObservableProperty]
    private string _feedbackText = string.Empty;

    [ObservableProperty]
    private bool _hasCorruptionNotice;

    public AppSettings BuildSettings()
    {
        var selectedAdapter = SelectedDefaultAdapter ?? AdapterOptionViewModel.AllInternet;
        var watchdog = new WatchdogOptions(
            EnableBackgroundSpike: EnableBackgroundSpike,
            BackgroundSpikeBytes: (long)Math.Round(BackgroundSpikeMb * BytesPerDecimalMb),
            BackgroundSpikeWindowSeconds: BackgroundSpikeWindowSeconds,
            BackgroundSpikeCooldownSeconds: BackgroundSpikeCooldownSeconds,
            EnableSessionBudget: EnableSessionBudget,
            SessionBudgetBytes: (long)Math.Round(SessionBudgetMb * BytesPerDecimalMb),
            EnableSessionBudgetWarning: EnableSessionBudgetWarning,
            SessionBudgetWarningRatio: SessionBudgetWarningPercent / 100.0,
            EnableBackgroundUpload: EnableBackgroundUpload,
            BackgroundUploadBytesPerSecond: (long)Math.Round(BackgroundUploadKbPerSecond * BytesPerDecimalKb),
            BackgroundUploadSustainedSeconds: BackgroundUploadSustainedSeconds,
            BackgroundUploadCooldownSeconds: BackgroundUploadCooldownSeconds,
            UnitMode: SelectedUnitMode);

        return new AppSettings(
            DefaultAdapterMode: selectedAdapter.Mode,
            DefaultAdapterId: selectedAdapter.AdapterId,
            ExcludePrivateLan: ExcludePrivateLan,
            UnitMode: SelectedUnitMode,
            Watchdog: watchdog,
            EnableToastNotifications: EnableToastNotifications,
            EnableAudioChime: EnableAudioChime,
            WindowTitlePrivacy: SelectedPrivacyMode,
            MinimizeToTray: MinimizeToTray,
            CloseToTray: CloseToTray).Sanitize();
    }

    [RelayCommand]
    public void SaveSettings()
    {
        var sanitized = BuildSettings();
        _settingsStore.Save(sanitized);
        LoadFromSettings(sanitized);
        HasCorruptionNotice = false;
        _onSettingsApplied?.Invoke(sanitized);
        RefreshStorageInfo();
        FeedbackText = "Settings saved.";
    }

    [RelayCommand]
    public void ResetDefaults()
    {
        LoadFromSettings(AppSettings.Default);
        FeedbackText = "Defaults restored. Click Save Settings to apply.";
    }

    [RelayCommand]
    public void RefreshStorageInfo()
    {
        RebuildAdapterOptions();
        var sizeBytes = _repository.GetDatabaseSizeBytes();
        DatabaseSizeText = ByteFormatter.FormatBytes(sizeBytes, SelectedUnitMode);
    }

    [RelayCommand]
    private void VacuumDatabase()
    {
        _repository.Vacuum();
        RefreshStorageInfo();
        FeedbackText = "Database vacuumed.";
    }

    [RelayCommand]
    private void ClearHistory()
    {
        var confirmed = _confirmationService.Confirm(
            "Clear All Session History",
            "Delete all saved sessions, timelines, and alerts? This cannot be undone.");
        if (!confirmed)
        {
            return;
        }

        _repository.DeleteAllSessions();
        _repository.Vacuum();
        RefreshStorageInfo();
        FeedbackText = "All session history cleared.";
    }

    private void LoadFromSettings(AppSettings settings)
    {
        var sanitized = settings.Sanitize();
        var watchdog = sanitized.EffectiveWatchdog;

        SelectedDefaultAdapter = sanitized.DefaultAdapterMode == AdapterSelectionMode.SpecificAdapter
            && !string.IsNullOrEmpty(sanitized.DefaultAdapterId)
            ? AdapterOptions.FirstOrDefault(
                opt => opt.Mode == AdapterSelectionMode.SpecificAdapter
                    && string.Equals(opt.AdapterId, sanitized.DefaultAdapterId, StringComparison.OrdinalIgnoreCase))
              ?? AdapterOptionViewModel.AllInternet
            : AdapterOptionViewModel.AllInternet;

        ExcludePrivateLan = sanitized.ExcludePrivateLan;
        SelectedUnitMode = sanitized.UnitMode;

        EnableBackgroundSpike = watchdog.EnableBackgroundSpike;
        BackgroundSpikeMb = watchdog.BackgroundSpikeBytes / (double)BytesPerDecimalMb;
        BackgroundSpikeWindowSeconds = watchdog.BackgroundSpikeWindowSeconds;
        BackgroundSpikeCooldownSeconds = watchdog.BackgroundSpikeCooldownSeconds;

        EnableSessionBudget = watchdog.EnableSessionBudget;
        SessionBudgetMb = watchdog.SessionBudgetBytes / (double)BytesPerDecimalMb;
        EnableSessionBudgetWarning = watchdog.EnableSessionBudgetWarning;
        SessionBudgetWarningPercent = (int)Math.Round(watchdog.SessionBudgetWarningRatio * 100.0);

        EnableBackgroundUpload = watchdog.EnableBackgroundUpload;
        BackgroundUploadKbPerSecond = watchdog.BackgroundUploadBytesPerSecond / (double)BytesPerDecimalKb;
        BackgroundUploadSustainedSeconds = watchdog.BackgroundUploadSustainedSeconds;
        BackgroundUploadCooldownSeconds = watchdog.BackgroundUploadCooldownSeconds;

        EnableToastNotifications = sanitized.EnableToastNotifications;
        EnableAudioChime = sanitized.EnableAudioChime;
        SelectedPrivacyMode = sanitized.WindowTitlePrivacy;
        MinimizeToTray = sanitized.MinimizeToTray;
        CloseToTray = sanitized.CloseToTray;
    }

    private void RebuildAdapterOptions()
    {
        var previousMode = SelectedDefaultAdapter?.Mode ?? AdapterSelectionMode.AllInternetAdapters;
        var previousId = SelectedDefaultAdapter?.AdapterId;

        AdapterOptions.Clear();
        AdapterOptions.Add(AdapterOptionViewModel.AllInternet);

        foreach (var adapter in _adapterMonitor.CurrentAdapters)
        {
            if (adapter.Kind == AdapterKind.Loopback)
            {
                continue;
            }

            AdapterOptions.Add(AdapterOptionViewModel.FromAdapter(adapter));
        }

        SelectedDefaultAdapter = previousMode == AdapterSelectionMode.SpecificAdapter && !string.IsNullOrEmpty(previousId)
            ? AdapterOptions.FirstOrDefault(
                opt => opt.Mode == AdapterSelectionMode.SpecificAdapter
                    && string.Equals(opt.AdapterId, previousId, StringComparison.OrdinalIgnoreCase))
              ?? AdapterOptionViewModel.AllInternet
            : AdapterOptionViewModel.AllInternet;
    }
}
