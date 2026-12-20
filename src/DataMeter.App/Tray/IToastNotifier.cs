namespace DataMeter.App.Tray;

public interface IToastNotifier
{
    void ShowToast(string title, string message, bool isWarning);
}
