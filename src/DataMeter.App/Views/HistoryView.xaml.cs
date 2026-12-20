using System.Windows.Controls;
using System.Windows.Input;
using DataMeter.App.ViewModels;

namespace DataMeter.App.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
    }

    private void OnGridMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is HistoryViewModel viewModel && viewModel.OpenReportCommand.CanExecute(null))
        {
            viewModel.OpenReportCommand.Execute(null);
        }
    }
}
