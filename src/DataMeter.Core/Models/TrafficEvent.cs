namespace DataMeter.Core.Models;

public readonly record struct TrafficEvent(
    long TimestampTicks,
    int ProcessId,
    TransportProtocol Protocol,
    TrafficDirection Direction,
    int ByteCount,
    IpAddressKey LocalAddress,
    ushort LocalPort,
    IpAddressKey RemoteAddress,
    ushort RemotePort);
