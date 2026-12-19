namespace DataMeter.Core.Models;

public sealed record AdapterInfo(
    string Id,
    string Name,
    string Description,
    AdapterKind Kind,
    bool IsUp,
    bool IsPhysicalInternet,
    string? Ssid,
    MeteredStatus MeteredStatus,
    IReadOnlyList<IpAddressKey> LocalAddresses);
