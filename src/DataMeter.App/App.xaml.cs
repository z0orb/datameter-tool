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

        var repository = _serviceProvider.GetRequiredService<ISessionRepository>();
        repository.Initialize();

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
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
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

        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<ISystemSettingsLauncher, WindowsSystemSettingsLauncher>();
        services.AddSingleton<IAppIconProvider, AppIconCache>();
        services.AddSingleton<IReportExportService, WpfReportExportService>();

        services.AddSingleton<TrayService>();
        services.AddSingleton<ITrayService>(sp => sp.GetRequiredService<TrayService>());
        services.AddSingleton<IToastNotifier>(sp => sp.GetRequiredService<TrayService>());
        services.AddSingleton<IAudioChimePlayer, SystemAudioChimePlayer>();
        services.AddSingleton<AlertNotifier>();
        services.AddSingleton<GamingModeController>();

        services.AddSingleton<LiveSessionViewModel>();
        services.AddSingleton<SessionReportViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();
    }
}
