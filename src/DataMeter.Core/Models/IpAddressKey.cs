using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace DataMeter.Core.Models;

public readonly record struct IpAddressKey(bool IsIPv6, ulong High, ulong Low)
{
    public bool IsUnspecified => High == 0 && Low == 0;

    public bool IsLoopback
    {
        get
        {
            if (!IsIPv6)
            {
                return ((uint)Low >> 24) == 127;
            }

            return High == 0 && Low == 1;
        }
    }

    public bool IsMulticast
    {
        get
        {
            if (!IsIPv6)
            {
                var firstOctet = (uint)Low >> 24;
                return firstOctet >= 224 && firstOctet <= 239;
            }

            return (High >> 56) == 0xFF;
        }
    }

    public bool IsBroadcast => !IsIPv6 && (uint)Low == 0xFFFF_FFFFu;

    public bool IsLinkLocal
    {
        get
        {
            if (!IsIPv6)
            {
                var ipv4 = (uint)Low;
                return (ipv4 & 0xFFFF_0000u) == 0xA9FE_0000u;
            }

            return (High & 0xFFC0_0000_0000_0000UL) == 0xFE80_0000_0000_0000UL;
        }
    }

    public bool IsPrivateLan
    {
        get
        {
            if (!IsIPv6)
            {
                var ipv4 = (uint)Low;
                var first = ipv4 >> 24;
                var second = (ipv4 >> 16) & 0xFF;

                // 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16
                return first == 10
                    || (first == 172 && second >= 16 && second <= 31)
                    || (first == 192 && second == 168);
            }

            // IPv6 ULA fc00::/7
            return (High & 0xFE00_0000_0000_0000UL) == 0xFC00_0000_0000_0000UL;
        }
    }

    public static IpAddressKey FromIPv4NetworkOrder(uint addressNetworkOrder)
    {
        var hostOrder = BinaryPrimitives.ReverseEndianness(addressNetworkOrder);
        return new IpAddressKey(false, 0, hostOrder);
    }

    public static IpAddressKey FromIPv4HostOrder(uint addressHostOrder)
    {
        return new IpAddressKey(false, 0, addressHostOrder);
    }

    public static IpAddressKey FromIPv4Bytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4)
        {
            throw new ArgumentException("IPv4 address requires 4 bytes.", nameof(bytes));
        }

        return new IpAddressKey(false, 0, BinaryPrimitives.ReadUInt32BigEndian(bytes));
    }

    public static IpAddressKey FromIPv6Bytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 16)
        {
            throw new ArgumentException("IPv6 address requires 16 bytes.", nameof(bytes));
        }

        var high = BinaryPrimitives.ReadUInt64BigEndian(bytes);
        var low = BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]);

        // Unwrap IPv4-mapped IPv6 addresses (::ffff:a.b.c.d) so filter lookups match IPv4 entries.
        if (high == 0 && (low >> 32) == 0x0000_FFFFUL)
        {
            return new IpAddressKey(false, 0, (uint)low);
        }

        return new IpAddressKey(true, high, low);
    }

    public static IpAddressKey FromIPAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        Span<byte> buffer = stackalloc byte[16];
        if (!address.TryWriteBytes(buffer, out var written))
        {
            throw new ArgumentException($"Unsupported IP address format: {address}", nameof(address));
        }

        if (address.AddressFamily == AddressFamily.InterNetwork && written == 4)
        {
            return FromIPv4Bytes(buffer[..4]);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6 && written == 16)
        {
            return FromIPv6Bytes(buffer[..16]);
        }

        throw new ArgumentException($"Unsupported address family: {address.AddressFamily}", nameof(address));
    }

    public IPAddress ToIPAddress()
    {
        if (!IsIPv6)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)Low);
            return new IPAddress(bytes);
        }

        Span<byte> v6Bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64BigEndian(v6Bytes, High);
        BinaryPrimitives.WriteUInt64BigEndian(v6Bytes[8..], Low);
        return new IPAddress(v6Bytes);
    }

    public override string ToString() => ToIPAddress().ToString();
}
