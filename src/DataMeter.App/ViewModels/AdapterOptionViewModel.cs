using DataMeter.Core.Models;

namespace DataMeter.App.ViewModels;

public sealed class AdapterOptionViewModel
{
    public static AdapterOptionViewModel AllInternet { get; } = new(
        AdapterSelectionMode.AllInternetAdapters,
        adapterId: null,
        adapter: null,
        displayLabel: "All Internet Adapters");

    private AdapterOptionViewModel(
        AdapterSelectionMode mode,
        string? adapterId,
        AdapterInfo? adapter,
        string displayLabel)
    {
        Mode = mode;
        AdapterId = adapterId;
        Adapter = adapter;
        DisplayLabel = displayLabel;
    }

    public AdapterSelectionMode Mode { get; }
    public string? AdapterId { get; }
    public AdapterInfo? Adapter { get; }
    public string DisplayLabel { get; }

    public static AdapterOptionViewModel FromAdapter(AdapterInfo adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        return new AdapterOptionViewModel(
            AdapterSelectionMode.SpecificAdapter,
            adapter.Id,
            adapter,
            FormatLabel(adapter));
    }

    public override string ToString() => DisplayLabel;

    private static string FormatLabel(AdapterInfo adapter)
    {
        var baseLabel = adapter.Kind switch
        {
            AdapterKind.Wifi when !string.IsNullOrWhiteSpace(adapter.Ssid) =>
                $"{adapter.Name} — {adapter.Ssid}",
            AdapterKind.UsbTethering =>
                $"{adapter.Name} [USB Tethering]",
            _ =>
                $"{adapter.Name} ({adapter.Kind})",
        };

        return adapter.IsUp ? baseLabel : $"{baseLabel} (Offline)";
    }
}
