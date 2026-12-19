using System.Runtime.InteropServices;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Capture.Etw;

public sealed class DnsCacheWarmStarter : IDnsCacheWarmStarter
{
    private const ushort DnsTypeA = 0x0001;
    private const ushort DnsTypeAaaa = 0x001C;
    private const uint DnsQueryCacheOnly = 0x0000_0010;
    private const uint DnsQueryNoWireQuery = 0x0000_0100;
    private const uint CacheOnlyOptions = DnsQueryNoWireQuery | DnsQueryCacheOnly;
    private const int DnsFreeFlat = 0;
    private const int DnsFreeRecordList = 1;
    private const int MaxCacheEntries = 2048;

    private readonly IClock _clock;

    public DnsCacheWarmStarter(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    public IReadOnlyList<DnsRecord> ReadLocalCache()
    {
        var results = new List<DnsRecord>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var nowTicks = _clock.UtcNow.UtcTicks;

        IntPtr head = IntPtr.Zero;
        try
        {
            if (DnsGetCacheDataTable(out head) == 0 || head == IntPtr.Zero)
            {
                return [];
            }

            var current = head;
            var count = 0;
            while (current != IntPtr.Zero && count < MaxCacheEntries)
            {
                count++;
                var entry = Marshal.PtrToStructure<DnsCacheEntry>(current);
                var next = entry.Next;

                if (entry.Name != IntPtr.Zero)
                {
                    var rawName = Marshal.PtrToStringUni(entry.Name);
                    var normalized = DomainNormalizer.NormalizeDomain(rawName);
                    if (normalized is not null && seenNames.Add(normalized))
                    {
                        var addresses = new List<IpAddressKey>();
                        var addressSet = new HashSet<IpAddressKey>();

                        QueryCacheAddresses(normalized, DnsTypeA, addresses, addressSet);
                        QueryCacheAddresses(normalized, DnsTypeAaaa, addresses, addressSet);

                        if (addresses.Count > 0)
                        {
                            results.Add(new DnsRecord(0, normalized, addresses, nowTicks));
                        }
                    }
                }

                current = next;
            }
        }
        catch
        {
            // Degrade gracefully when the Windows DNS client cache is unavailable.
        }
        finally
        {
            FreeCacheDataTable(head);
        }

        return results;
    }

    private static void QueryCacheAddresses(
        string domain,
        ushort recordType,
        List<IpAddressKey> addresses,
        HashSet<IpAddressKey> seen)
    {
        IntPtr recordList = IntPtr.Zero;
        try
        {
            var status = DnsQuery_W(domain, recordType, CacheOnlyOptions, IntPtr.Zero, out recordList, IntPtr.Zero);
            if (status != 0 || recordList == IntPtr.Zero)
            {
                return;
            }

            var current = recordList;
            var safety = 0;
            Span<byte> ipv4 = stackalloc byte[4];
            Span<byte> ipv6 = stackalloc byte[16];
            while (current != IntPtr.Zero && safety < 64)
            {
                safety++;
                var next = Marshal.ReadIntPtr(current, 0);
                var type = (ushort)Marshal.ReadInt16(current, IntPtr.Size * 2);
                var dataLength = (ushort)Marshal.ReadInt16(current, IntPtr.Size * 2 + 2);

                // On x64: pNext(8) + pName(8) + wType(2) + wDataLength(2) + Flags(4) + dwTtl(4) + dwReserved(4) = 32 bytes.
                var dataOffset = IntPtr.Size * 2 + 16;

                if (type == DnsTypeA && dataLength >= 4)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        ipv4[i] = Marshal.ReadByte(current, dataOffset + i);
                    }

                    var key = IpAddressKey.FromIPv4Bytes(ipv4);
                    if (!key.IsUnspecified && seen.Add(key))
                    {
                        addresses.Add(key);
                    }
                }
                else if (type == DnsTypeAaaa && dataLength >= 16)
                {
                    for (var i = 0; i < 16; i++)
                    {
                        ipv6[i] = Marshal.ReadByte(current, dataOffset + i);
                    }

                    var key = IpAddressKey.FromIPv6Bytes(ipv6);
                    if (!key.IsUnspecified && seen.Add(key))
                    {
                        addresses.Add(key);
                    }
                }

                current = next;
            }
        }
        catch
        {
            // Ignore per-domain cache lookup errors.
        }
        finally
        {
            if (recordList != IntPtr.Zero)
            {
                DnsRecordListFree(recordList, DnsFreeRecordList);
            }
        }
    }

    private static void FreeCacheDataTable(IntPtr head)
    {
        var current = head;
        var safety = 0;
        while (current != IntPtr.Zero && safety < MaxCacheEntries * 2)
        {
            safety++;
            var entry = Marshal.PtrToStructure<DnsCacheEntry>(current);
            var next = entry.Next;
            if (entry.Name != IntPtr.Zero)
            {
                DnsFree(entry.Name, DnsFreeFlat);
            }

            DnsFree(current, DnsFreeFlat);
            current = next;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DnsCacheEntry
    {
        public IntPtr Next;
        public IntPtr Name;
        public ushort Type;
        public ushort DataLength;
        public uint Flags;
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsGetCacheDataTable")]
    private static extern int DnsGetCacheDataTable(out IntPtr entry);

    [DllImport("dnsapi.dll", EntryPoint = "DnsQuery_W", CharSet = CharSet.Unicode)]
    private static extern int DnsQuery_W(
        string name,
        ushort type,
        uint options,
        IntPtr extra,
        out IntPtr queryResults,
        IntPtr reserved);

    [DllImport("dnsapi.dll", EntryPoint = "DnsRecordListFree")]
    private static extern void DnsRecordListFree(IntPtr recordList, int freeType);

    [DllImport("dnsapi.dll", EntryPoint = "DnsFree")]
    private static extern void DnsFree(IntPtr data, int freeType);
}
