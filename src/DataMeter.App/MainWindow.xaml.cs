using System.ComponentModel;
using System.Windows;
using DataMeter.App.Tray;
using DataMeter.App.ViewModels;

namespace DataMeter.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly GamingModeController _gamingModeController;
    private readonly ITrayService _trayService;
    private bool _isExplicitExit;

    public MainWindow(
        MainWindowViewModel viewModel,
        GamingModeController gamingModeController,
        ITrayService trayService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _gamingModeController = gamingModeController;
        _trayService = trayService;
        DataContext = viewModel;

        _viewModel.LiveSession.MinimizeToTrayRequested += HideToTray;
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
    }

    public void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
        _gamingModeController.EnterGamingMode();
    }

    public void RestoreFromTray()
    {
        Dispatcher.Invoke(() =>
        {
            ShowInTaskbar = true;
            if (!IsVisible)
            {
                Show();
            }

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
            Focus();
            _gamingModeController.ExitGamingMode();
        });
    }

    public void ExitApplication()
    {
        _isExplicitExit = true;
        _gamingModeController.ExitGamingMode();

        if (_viewModel.LiveSession.CanStop && _viewModel.LiveSession.StopSessionCommand.CanExecute(null))
        {
            _viewModel.LiveSession.StopSessionCommand.Execute(null);
        }

        _trayService.Dispose();
        Close();
        Application.Current.Shutdown();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _trayService.MinimizeToTray)
        {
            HideToTray();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_isExplicitExit && _trayService.CloseToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        _viewModel.LiveSession.MinimizeToTrayRequested -= HideToTray;
        StateChanged -= OnWindowStateChanged;
        Closing -= OnWindowClosing;
    }
}
