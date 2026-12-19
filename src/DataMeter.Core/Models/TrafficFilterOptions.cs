namespace DataMeter.Core.Models;

public sealed record TrafficFilterOptions(
    AdapterSelectionMode Mode = AdapterSelectionMode.AllInternetAdapters,
    string? SelectedAdapterId = null,
    bool ExcludePrivateLan = true);
