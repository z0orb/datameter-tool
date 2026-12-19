using System.Buffers.Binary;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;
using Microsoft.Diagnostics.Tracing;

namespace DataMeter.Capture.Etw;

public sealed class EtwNetworkCapture : INetworkCaptureSource
{
    private readonly EtwSessionManager _sessionManager;
    private readonly IClock _clock;
    private bool _subscribed;
    private bool _disposed;

    public EtwNetworkCapture(EtwSessionManager sessionManager, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(sessionManager);
        ArgumentNullException.ThrowIfNull(clock);

        _sessionManager = sessionManager;
        _clock = clock;
    }

    public event Action<TrafficEvent>? TrafficReceived;
    public long DroppedEventCount => _sessionManager.EventsLost;
    public bool IsRunning => _subscribed && _sessionManager.IsRunning;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_subscribed)
        {
            _sessionManager.DynamicEventReceived += OnDynamicEvent;
            _subscribed = true;
        }

        _sessionManager.Start();
    }

    public void Stop()
    {
        if (_subscribed)
        {
            _sessionManager.DynamicEventReceived -= OnDynamicEvent;
            _subscribed = false;
        }

        _sessionManager.Stop();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    private unsafe void OnDynamicEvent(TraceEvent data)
    {
        if (data.ProviderGuid != EtwProviderGuids.KernelNetwork)
        {
            return;
        }

        var handler = TrafficReceived;
        if (handler is null)
        {
            return;
        }

        // Standard Microsoft-Windows-Kernel-Network event IDs:
        // TCP IPv4: 10 Send, 11 Recv | TCP IPv6: 26 Send, 27 Recv
        // UDP IPv4: 42 Send, 43 Recv | UDP IPv6: 58 Send, 59 Recv
        TransportProtocol protocol;
        TrafficDirection direction;
        bool isIPv6;

        switch ((int)data.ID)
        {
            case 10:
                protocol = TransportProtocol.Tcp;
                direction = TrafficDirection.Outbound;
                isIPv6 = false;
                break;
            case 11:
                protocol = TransportProtocol.Tcp;
                direction = TrafficDirection.Inbound;
                isIPv6 = false;
                break;
            case 26:
                protocol = TransportProtocol.Tcp;
                direction = TrafficDirection.Outbound;
                isIPv6 = true;
                break;
            case 27:
                protocol = TransportProtocol.Tcp;
                direction = TrafficDirection.Inbound;
                isIPv6 = true;
                break;
            case 42:
                protocol = TransportProtocol.Udp;
                direction = TrafficDirection.Outbound;
                isIPv6 = false;
                break;
            case 43:
                protocol = TransportProtocol.Udp;
                direction = TrafficDirection.Inbound;
                isIPv6 = false;
                break;
            case 58:
                protocol = TransportProtocol.Udp;
                direction = TrafficDirection.Outbound;
                isIPv6 = true;
                break;
            case 59:
                protocol = TransportProtocol.Udp;
                direction = TrafficDirection.Inbound;
                isIPv6 = true;
                break;
            default:
                return;
        }

        var minLength = isIPv6 ? 44 : 20;
        if (data.EventDataLength < minLength || data.DataStart == IntPtr.Zero)
        {
            return;
        }

        var span = new ReadOnlySpan<byte>((void*)data.DataStart, data.EventDataLength);

        var pid = BinaryPrimitives.ReadInt32LittleEndian(span);
        var size = BinaryPrimitives.ReadInt32LittleEndian(span[4..]);
        if (size <= 0)
        {
            return;
        }

        IpAddressKey daddr;
        IpAddressKey saddr;
        ushort dport;
        ushort sport;

        if (!isIPv6)
        {
            daddr = IpAddressKey.FromIPv4Bytes(span.Slice(8, 4));
            saddr = IpAddressKey.FromIPv4Bytes(span.Slice(12, 4));
            dport = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(16, 2));
            sport = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(18, 2));
        }
        else
        {
            daddr = IpAddressKey.FromIPv6Bytes(span.Slice(8, 16));
            saddr = IpAddressKey.FromIPv6Bytes(span.Slice(24, 16));
            dport = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(40, 2));
            sport = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(42, 2));
        }

        // In Microsoft-Windows-Kernel-Network, TCP Send/Recv (10,11,26,27) always log local in saddr/sport
        // and remote in daddr/dport (TCB tuple). Connectionless UDP Recv (43,59) logs IP-header src/dst
        // so daddr/dport is local and saddr/sport is remote.
        var isUdpRecv = protocol == TransportProtocol.Udp && direction == TrafficDirection.Inbound;
        var (localAddr, localPort, remoteAddr, remotePort) = isUdpRecv
            ? (daddr, dport, saddr, sport)
            : (saddr, sport, daddr, dport);

        handler(new TrafficEvent(
            _clock.TimestampTicks,
            pid >= 0 ? pid : data.ProcessID,
            protocol,
            direction,
            size,
            localAddr,
            localPort,
            remoteAddr,
            remotePort));
    }
}
