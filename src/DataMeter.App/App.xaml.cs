using System.Windows;
using DataMeter.App.Diagnostics;
using DataMeter.App.Services;
using DataMeter.App.Tray;
using DataMeter.App.ViewModels;
using DataMeter.Capture.Etw;
using DataMeter.Capture.Network;
using DataMeter.Capture.Processes;
using DataMeter.Capture.Window;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Engine;
using DataMeter.Core.Watchdog;
using DataMeter.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DataMeter.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var crashLogger = _serviceProvider.GetRequiredService<CrashLogger>();
        crashLogger.Attach(this);
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;

        var repository = _serviceProvider.GetRequiredService<ISessionRepository>();
        repository.Initialize();

        var settingsStore = _serviceProvider.GetRequiredService<ISettingsStore>();
        var initialSettings = settingsStore.Load();
        ApplySettings(initialSettings);

        var mainViewModel = _serviceProvider.GetRequiredService<MainWindowViewModel>();
        mainViewModel.InitializeStartupRecovery();

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;

        var trayService = _serviceProvider.GetRequiredService<TrayService>();
        var alertNotifier = _serviceProvider.GetRequiredService<AlertNotifier>();
        trayService.StartRequested += () =>
        {
            if (mainViewModel.LiveSession.StartSessionCommand.CanExecute(null))
            {
                mainViewModel.LiveSession.StartSessionCommand.Execute(null);
            }
        };
        trayService.PauseRequested += () =>
        {
            if (mainViewModel.LiveSession.PauseSessionCommand.CanExecute(null))
            {
                mainViewModel.LiveSession.PauseSessionCommand.Execute(null);
            }
        };
        trayService.ResumeRequested += () =>
        {
            if (mainViewModel.LiveSession.ResumeSessionCommand.CanExecute(null))
            {
                mainViewModel.LiveSession.ResumeSessionCommand.Execute(null);
            }
        };
        trayService.StopRequested += () =>
        {
            if (mainViewModel.LiveSession.StopSessionCommand.CanExecute(null))
            {
                mainViewModel.LiveSession.StopSessionCommand.Execute(null);
            }
        };
        trayService.AudioChimeToggled += enabled =>
        {
            alertNotifier.AudioChimeEnabled = enabled;
            mainViewModel.LiveSession.AudioChimeEnabled = enabled;
        };
        trayService.Initialize(mainWindow.RestoreFromTray, mainWindow.ExitApplication);

        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }

    private static void OnProcessExit(object? sender, EventArgs e)
    {
        try
        {
            EtwSessionManager.CleanupStaleSession();
        }
        catch
        {
            // Best-effort cleanup on process termination.
        }
    }

    private void ApplySettings(Core.Models.AppSettings settings)
    {
        if (_serviceProvider is null)
        {
            return;
        }

        var sanitized = settings.Sanitize();

        _serviceProvider.GetRequiredService<WatchdogEvaluator>().UpdateOptions(sanitized.EffectiveWatchdog);

        var alertNotifier = _serviceProvider.GetRequiredService<AlertNotifier>();
        alertNotifier.ToastsEnabled = sanitized.EnableToastNotifications;
        alertNotifier.AudioChimeEnabled = sanitized.EnableAudioChime;

        var windowMonitor = _serviceProvider.GetRequiredService<IWindowTitleMonitor>();
        windowMonitor.PrivacyMode = sanitized.WindowTitlePrivacy;

        var trayService = _serviceProvider.GetRequiredService<TrayService>();
        trayService.MinimizeToTray = sanitized.MinimizeToTray;
        trayService.UnitMode = sanitized.UnitMode;
        trayService.SyncCloseToTrayState(sanitized.CloseToTray);
        trayService.SyncAudioChimeState(sanitized.EnableAudioChime);

        var liveVm = _serviceProvider.GetRequiredService<LiveSessionViewModel>();
        liveVm.ApplySettings(sanitized);

        var reportVm = _serviceProvider.GetRequiredService<SessionReportViewModel>();
        reportVm.UnitMode = sanitized.UnitMode;
        reportVm.RefreshUnitFormatting();

        var historyVm = _serviceProvider.GetRequiredService<HistoryViewModel>();
        historyVm.UnitMode = sanitized.UnitMode;

        var compareVm = _serviceProvider.GetRequiredService<CompareViewModel>();
        compareVm.UnitMode = sanitized.UnitMode;
    }

    private void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<CrashLogger>();

        services.AddSingleton<IServiceResolver, ScmServiceResolver>();
        services.AddSingleton<IProcessMetadataResolver, ProcessMetadataResolver>();
        services.AddSingleton<IAdapterMonitor, WindowsAdapterMonitor>();

        services.AddSingleton<EtwSessionManager>(_ => new EtwSessionManager());
        services.AddSingleton<INetworkCaptureSource, EtwNetworkCapture>();
        services.AddSingleton<IProcessMonitor, EtwProcessMonitor>();
        services.AddSingleton<IDnsMonitor, EtwDnsMonitor>();
        services.AddSingleton<IDnsCacheWarmStarter, DnsCacheWarmStarter>();
        services.AddSingleton<IWindowTitleMonitor, Win32ForegroundMonitor>();

        services.AddSingleton<DnsCorrelationCache>();
        services.AddSingleton<TrafficFilter>();
        services.AddSingleton<SpikeDetector>();
        services.AddSingleton<ActionClassifier>();
        services.AddSingleton<WatchdogEvaluator>();
        services.AddSingleton<SessionAggregator>();
        services.AddSingleton<SessionController>();

        services.AddSingleton<SqliteConnectionFactory>(_ => new SqliteConnectionFactory());
        services.AddSingleton<SchemaMigrator>();
        services.AddSingleton<ISessionRepository, SessionRepository>();
        services.AddSingleton<ISettingsStore>(_ => new JsonSettingsStore());

        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<ISystemSettingsLauncher, WindowsSystemSettingsLauncher>();
        services.AddSingleton<IAppIconProvider, AppIconCache>();
        services.AddSingleton<IReportExportService, WpfReportExportService>();
        services.AddSingleton<IConfirmationDialogService, WpfConfirmationDialogService>();

        services.AddSingleton<TrayService>();
        services.AddSingleton<ITrayService>(sp => sp.GetRequiredService<TrayService>());
        services.AddSingleton<IToastNotifier>(sp => sp.GetRequiredService<TrayService>());
        services.AddSingleton<IAudioChimePlayer, SystemAudioChimePlayer>();
        services.AddSingleton<AlertNotifier>();
        services.AddSingleton<GamingModeController>();

        services.AddSingleton<LiveSessionViewModel>();
        services.AddSingleton<SessionReportViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<CompareViewModel>();
        services.AddSingleton<SettingsViewModel>(sp => new SettingsViewModel(
            sp.GetRequiredService<ISettingsStore>(),
            sp.GetRequiredService<ISessionRepository>(),
            sp.GetRequiredService<IAdapterMonitor>(),
            sp.GetRequiredService<IConfirmationDialogService>(),
            ApplySettings));
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();
    }
}
