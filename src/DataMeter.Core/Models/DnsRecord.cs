namespace DataMeter.Core.Models;

public sealed record DnsRecord(
    int ProcessId,
    string Domain,
    IReadOnlyList<IpAddressKey> Addresses,
    long TimestampTicks);
