using System.Windows;
using DataMeter.App.Diagnostics;
using DataMeter.App.Services;
using DataMeter.App.ViewModels;
using DataMeter.Capture.Etw;
using DataMeter.Capture.Network;
using DataMeter.Capture.Processes;
using DataMeter.Capture.Window;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Engine;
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

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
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
        services.AddSingleton<ActionClassifier>();
        services.AddSingleton<SessionAggregator>();
        services.AddSingleton<SessionController>();

        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<ISystemSettingsLauncher, WindowsSystemSettingsLauncher>();
        services.AddSingleton<IAppIconProvider, AppIconCache>();

        services.AddSingleton<LiveSessionViewModel>();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<MainWindow>();
    }
}
