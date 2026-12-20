namespace DataMeter.App.Tray;

public sealed class GamingModeController
{
    private readonly object _syncLock = new();
    private volatile bool _isGamingModeActive;

    public bool IsGamingModeActive => _isGamingModeActive;

    public event Action? EnteredGamingMode;
    public event Action? ExitedGamingMode;

    public void EnterGamingMode()
    {
        lock (_syncLock)
        {
            if (_isGamingModeActive)
            {
                return;
            }

            _isGamingModeActive = true;
        }

        EnteredGamingMode?.Invoke();
    }

    public void ExitGamingMode()
    {
        lock (_syncLock)
        {
            if (!_isGamingModeActive)
            {
                return;
            }

            _isGamingModeActive = false;
        }

        ExitedGamingMode?.Invoke();
    }
}
