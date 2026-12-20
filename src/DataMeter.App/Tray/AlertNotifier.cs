using DataMeter.Core.Models;

namespace DataMeter.App.Tray;

public sealed class AlertNotifier
{
    private readonly IToastNotifier _toastNotifier;
    private readonly IAudioChimePlayer _audioChimePlayer;

    public AlertNotifier(IToastNotifier toastNotifier, IAudioChimePlayer audioChimePlayer)
    {
        ArgumentNullException.ThrowIfNull(toastNotifier);
        ArgumentNullException.ThrowIfNull(audioChimePlayer);
        _toastNotifier = toastNotifier;
        _audioChimePlayer = audioChimePlayer;
    }

    public bool ToastsEnabled { get; set; } = true;
    public bool AudioChimeEnabled { get; set; } = true;

    public event Action<AlertEvent>? AlertDispatched;

    public void Notify(AlertEvent alert)
    {
        ArgumentNullException.ThrowIfNull(alert);

        var isWarning = alert.RuleType != WatchdogRuleType.SessionBudgetWarning;
        if (ToastsEnabled)
        {
            _toastNotifier.ShowToast(alert.Title, alert.Message, isWarning);
        }

        if (AudioChimeEnabled)
        {
            _audioChimePlayer.PlayAlertChime();
        }

        AlertDispatched?.Invoke(alert);
    }
}
