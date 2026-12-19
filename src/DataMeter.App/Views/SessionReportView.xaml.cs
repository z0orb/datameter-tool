using System.Windows;
using System.Windows.Controls;
using DataMeter.App.ViewModels;

namespace DataMeter.App.Views;

public partial class SessionReportView : UserControl
{
    private SessionReportViewModel? _viewModel;

    public SessionReportView()
    {
        InitializeComponent();
        ReportTimeline.IsInteractive = true;
        ReportTimeline.SetFullSessionMode(true);
        ReportTimeline.RangeSelected += OnTimelineRangeSelected;

        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Attach(DataContext as SessionReportViewModel);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Detach();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded)
        {
            Attach(e.NewValue as SessionReportViewModel);
        }
    }

    private void Attach(SessionReportViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
        {
            return;
        }

        Detach();
        _viewModel = viewModel;
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.ReportLoaded += OnReportLoaded;
        _viewModel.SelectedRangeChanged += OnSelectedRangeChanged;
        HydrateTimeline();
    }

    private void Detach()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.ReportLoaded -= OnReportLoaded;
        _viewModel.SelectedRangeChanged -= OnSelectedRangeChanged;
        _viewModel = null;
    }

    private void OnReportLoaded()
    {
        HydrateTimeline();
    }

    private void HydrateTimeline()
    {
        if (_viewModel is null)
        {
            return;
        }

        ReportTimeline.SetFullSessionMode(true);
        ReportTimeline.Hydrate(_viewModel.TimelinePoints);
        ReportTimeline.SetSpikes(_viewModel.RawSpikes);
        ReportTimeline.SetSelectedRange(null, null);
    }

    private void OnSelectedRangeChanged(int? startSecond, int? endSecond)
    {
        ReportTimeline.SetSelectedRange(startSecond, endSecond);
    }

    private void OnTimelineRangeSelected(int startSecond, int endSecond)
    {
        _viewModel?.InspectRange(startSecond, endSecond);
    }
}
