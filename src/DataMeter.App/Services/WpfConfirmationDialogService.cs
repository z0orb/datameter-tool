using System.Windows;

namespace DataMeter.App.Services;

public sealed class WpfConfirmationDialogService : IConfirmationDialogService
{
    public bool Confirm(string title, string message)
    {
        return MessageBox.Show(
            message,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
