using System.Windows;
using DataMeter.App.ViewModels;

namespace DataMeter.App;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
