using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public MainWindowViewModel(LiveSessionViewModel liveSession)
    {
        ArgumentNullException.ThrowIfNull(liveSession);
        LiveSession = liveSession;
        LiveSession.PropertyChanged += OnLiveSessionPropertyChanged;
    }

    public LiveSessionViewModel LiveSession { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SectionTitle))]
    [NotifyPropertyChangedFor(nameof(SectionDescription))]
    [NotifyPropertyChangedFor(nameof(IsLiveSelected))]
    [NotifyPropertyChangedFor(nameof(IsHistorySelected))]
    [NotifyPropertyChangedFor(nameof(IsCompareSelected))]
    [NotifyPropertyChangedFor(nameof(IsSettingsSelected))]
    private NavigationSection _selectedSection = NavigationSection.Live;

    public string StatusBarText => LiveSession.SessionState switch
    {
        SessionState.Running => "DataMeter · Logging · Read-Only ETW Monitor",
        SessionState.Paused => "DataMeter · Paused · Read-Only ETW Monitor",
        _ => "DataMeter · Ready · Read-Only ETW Monitor",
    };

    public string SectionTitle => SelectedSection switch
    {
        NavigationSection.Live => "Live Session",
        NavigationSection.History => "Session History",
        NavigationSection.Compare => "Compare Sessions",
        NavigationSection.Settings => "Settings",
        _ => "Live Session",
    };

    public string SectionDescription => SelectedSection switch
    {
        NavigationSection.Live => "Start a logging session to monitor real-time per-application upload and download usage over your selected adapter.",
        NavigationSection.History => "Browse completed and recovered logging sessions, inspect reports, and manage session notes.",
        NavigationSection.Compare => "Compare two saved sessions side by side, including total MB and normalized MB/hour rates.",
        NavigationSection.Settings => "Configure adapter defaults, data units, watchdog alert thresholds, privacy options, and tray behavior.",
        _ => string.Empty,
    };

    public bool IsLiveSelected => SelectedSection == NavigationSection.Live;
    public bool IsHistorySelected => SelectedSection == NavigationSection.History;
    public bool IsCompareSelected => SelectedSection == NavigationSection.Compare;
    public bool IsSettingsSelected => SelectedSection == NavigationSection.Settings;

    public void Dispose()
    {
        LiveSession.PropertyChanged -= OnLiveSessionPropertyChanged;
    }

    [RelayCommand]
    private void Navigate(NavigationSection section)
    {
        SelectedSection = section;
    }

    private void OnLiveSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LiveSessionViewModel.SessionState))
        {
            OnPropertyChanged(nameof(StatusBarText));
        }
    }
}
