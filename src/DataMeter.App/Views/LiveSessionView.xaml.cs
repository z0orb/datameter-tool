using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using DataMeter.App.ViewModels;

namespace DataMeter.App.Views;

public partial class LiveSessionView : UserControl
{
    private LiveSessionViewModel? _viewModel;

    public LiveSessionView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Attach(DataContext as LiveSessionViewModel);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Detach();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded)
        {
            Attach(e.NewValue as LiveSessionViewModel);
        }
    }

    private void Attach(LiveSessionViewModel? viewModel)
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

        Timeline.SetFullSessionMode(_viewModel.IsFullSessionChart);
        Timeline.Hydrate(_viewModel.TimelineHistory);

        _viewModel.TimelinePointAdded += OnTimelinePointAdded;
        _viewModel.TimelineHydrateRequested += OnTimelineHydrateRequested;
        _viewModel.TimelineResetRequested += OnTimelineResetRequested;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void Detach()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.TimelinePointAdded -= OnTimelinePointAdded;
        _viewModel.TimelineHydrateRequested -= OnTimelineHydrateRequested;
        _viewModel.TimelineResetRequested -= OnTimelineResetRequested;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    private void OnTimelinePointAdded(TimelinePoint point)
    {
        Timeline.AppendPoint(point);
    }

    private void OnTimelineHydrateRequested(IReadOnlyList<TimelinePoint> points)
    {
        Timeline.Hydrate(points);
    }

    private void OnTimelineResetRequested()
    {
        Timeline.Reset();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LiveSessionViewModel.IsFullSessionChart) && _viewModel is not null)
        {
            Timeline.SetFullSessionMode(_viewModel.IsFullSessionChart);
        }
    }
}
