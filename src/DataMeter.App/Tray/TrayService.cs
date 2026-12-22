using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;
using DataMeter.App.Services;
using DataMeter.Core.Models;
using H.NotifyIcon;
using H.NotifyIcon.Core;

namespace DataMeter.App.Tray;

public sealed class TrayService : ITrayService
{
    private readonly IUiDispatcher _uiDispatcher;
    private TaskbarIcon? _taskbarIcon;
    private MenuItem? _startItem;
    private MenuItem? _pauseItem;
    private MenuItem? _resumeItem;
    private MenuItem? _stopItem;
    private MenuItem? _chimeItem;
    private MenuItem? _closeToTrayItem;

    private SessionState _lastSessionState = SessionState.Idle;
    private TrayState? _appliedTrayState;
    private string? _appliedTooltip;
    private SessionState? _appliedMenuSessionState;
    private bool _hasUnreadAlert;
    private long _lastTickRxBytes;
    private long _lastTickTxBytes;
    private long _lastTotalBytes;
    private bool _disposed;

    public TrayService(IUiDispatcher uiDispatcher)
    {
        ArgumentNullException.ThrowIfNull(uiDispatcher);
        _uiDispatcher = uiDispatcher;
    }

    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public ByteUnitMode UnitMode { get; set; } = ByteUnitMode.Decimal;

    public event Action? StartRequested;
    public event Action? PauseRequested;
    public event Action? ResumeRequested;
    public event Action? StopRequested;
    public event Action<bool>? AudioChimeToggled;

    public void Initialize(Action openWindow, Action exitApplication)
    {
        ArgumentNullException.ThrowIfNull(openWindow);
        ArgumentNullException.ThrowIfNull(exitApplication);

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed || _taskbarIcon is not null)
            {
                return;
            }

            var contextMenu = BuildContextMenu(openWindow, exitApplication);
            var openCommand = new RelayCommand(openWindow);

            var initialTooltip = TrayStatusFormatter.FormatTooltip(TrayState.Idle, 0, 0, 0);
            _taskbarIcon = new TaskbarIcon
            {
                ToolTipText = initialTooltip,
                Icon = TrayIconFactory.CreateIconCopy(TrayState.Idle),
                ContextMenu = contextMenu,
                LeftClickCommand = openCommand,
                DoubleClickCommand = openCommand,
                NoLeftClickDelay = true,
            };

            _appliedTrayState = TrayState.Idle;
            _appliedTooltip = initialTooltip;
            _appliedMenuSessionState = SessionState.Idle;

            _taskbarIcon.ForceCreate(enablesEfficiencyMode: false);
            ApplyMenuState(SessionState.Idle);
        });
    }

    public void SyncAudioChimeState(bool enabled)
    {
        _uiDispatcher.Invoke(() =>
        {
            if (_chimeItem is not null)
            {
                _chimeItem.IsChecked = enabled;
            }
        });
    }

    public void SyncCloseToTrayState(bool enabled)
    {
        CloseToTray = enabled;
        _uiDispatcher.Invoke(() =>
        {
            if (_closeToTrayItem is not null)
            {
                _closeToTrayItem.IsChecked = enabled;
            }
        });
    }

    public void UpdateState(SessionState sessionState, bool hasUnreadAlert, long tickRxBytes, long tickTxBytes, long totalBytes)
    {
        _lastSessionState = sessionState;
        _hasUnreadAlert = hasUnreadAlert;
        _lastTickRxBytes = tickRxBytes;
        _lastTickTxBytes = tickTxBytes;
        _lastTotalBytes = totalBytes;

        var trayState = TrayStatusFormatter.ResolveState(sessionState, hasUnreadAlert);
        var tooltip = TrayStatusFormatter.FormatTooltip(trayState, tickRxBytes, tickTxBytes, totalBytes, UnitMode);

        if (_appliedTrayState == trayState
            && _appliedMenuSessionState == sessionState
            && string.Equals(_appliedTooltip, tooltip, StringComparison.Ordinal))
        {
            return;
        }

        _uiDispatcher.Invoke(() =>
        {
            if (_disposed || _taskbarIcon is null)
            {
                return;
            }

            if (_appliedTrayState != trayState)
            {
                // H.NotifyIcon disposes the previous Icon instance when Icon changes, so pass an owned clone.
                _taskbarIcon.Icon = TrayIconFactory.CreateIconCopy(trayState);
                _appliedTrayState = trayState;
            }

            if (!string.Equals(_appliedTooltip, tooltip, StringComparison.Ordinal))
            {
                _taskbarIcon.ToolTipText = tooltip;
                _appliedTooltip = tooltip;
            }

            if (_appliedMenuSessionState != sessionState)
            {
                ApplyMenuState(sessionState);
                _appliedMenuSessionState = sessionState;
            }
        });
    }

    public void ClearAlertIndicator()
    {
        UpdateState(_lastSessionState, hasUnreadAlert: false, _lastTickRxBytes, _lastTickTxBytes, _lastTotalBytes);
    }

    public void ShowToast(string title, string message, bool isWarning)
    {
        _uiDispatcher.Invoke(() =>
        {
            if (_disposed || _taskbarIcon is null)
            {
                return;
            }

            try
            {
                var icon = isWarning ? NotificationIcon.Warning : NotificationIcon.Info;
                _taskbarIcon.ShowNotification(title, message, icon);
            }
            catch
            {
                // Ignore shell notification failures (e.g. policy-disabled balloon tips).
            }
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _uiDispatcher.Invoke(() =>
        {
            _taskbarIcon?.Dispose();
            _taskbarIcon = null;
            _appliedTrayState = null;
            _appliedTooltip = null;
            _appliedMenuSessionState = null;
        });
    }

    private ContextMenu BuildContextMenu(Action openWindow, Action exitApplication)
    {
        var menu = new ContextMenu();

        var openItem = new MenuItem { Header = "Open DataMeter", FontWeight = FontWeights.SemiBold };
        openItem.Click += (_, _) => openWindow();
        menu.Items.Add(openItem);

        menu.Items.Add(new Separator());

        _startItem = new MenuItem { Header = "Start Session" };
        _startItem.Click += (_, _) => StartRequested?.Invoke();
        menu.Items.Add(_startItem);

        _pauseItem = new MenuItem { Header = "Pause Session" };
        _pauseItem.Click += (_, _) => PauseRequested?.Invoke();
        menu.Items.Add(_pauseItem);

        _resumeItem = new MenuItem { Header = "Resume Session" };
        _resumeItem.Click += (_, _) => ResumeRequested?.Invoke();
        menu.Items.Add(_resumeItem);

        _stopItem = new MenuItem { Header = "Stop Session" };
        _stopItem.Click += (_, _) => StopRequested?.Invoke();
        menu.Items.Add(_stopItem);

        menu.Items.Add(new Separator());

        _chimeItem = new MenuItem
        {
            Header = "Audio Alert Chime",
            IsCheckable = true,
            IsChecked = true,
        };
        _chimeItem.Click += (_, _) => AudioChimeToggled?.Invoke(_chimeItem.IsChecked);
        menu.Items.Add(_chimeItem);

        _closeToTrayItem = new MenuItem
        {
            Header = "Close to Tray",
            IsCheckable = true,
            IsChecked = CloseToTray,
        };
        _closeToTrayItem.Click += (_, _) => CloseToTray = _closeToTrayItem.IsChecked;
        menu.Items.Add(_closeToTrayItem);

        menu.Items.Add(new Separator());

        var exitItem = new MenuItem { Header = "Exit DataMeter" };
        exitItem.Click += (_, _) => exitApplication();
        menu.Items.Add(exitItem);

        return menu;
    }

    private void ApplyMenuState(SessionState state)
    {
        if (_startItem is not null)
        {
            _startItem.IsEnabled = state is SessionState.Idle or SessionState.Stopped;
        }

        if (_pauseItem is not null)
        {
            _pauseItem.IsEnabled = state == SessionState.Running;
            _pauseItem.Visibility = state == SessionState.Paused ? Visibility.Collapsed : Visibility.Visible;
        }

        if (_resumeItem is not null)
        {
            _resumeItem.IsEnabled = state == SessionState.Paused;
            _resumeItem.Visibility = state == SessionState.Paused ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_stopItem is not null)
        {
            _stopItem.IsEnabled = state is SessionState.Running or SessionState.Paused;
        }
    }
}
