using System.Runtime.InteropServices;
using DataMeter.Core.Abstractions;

namespace DataMeter.Capture.Processes;

public sealed class ScmServiceResolver : IServiceResolver
{
    private const uint ScManagerEnumerateService = 0x0004;
    private const int ScEnumProcessInfo = 0;
    private const uint ServiceWin32 = 0x00000030;
    private const uint ServiceActive = 0x00000001;
    private static readonly TimeSpan MinRefreshInterval = TimeSpan.FromSeconds(2);

    private readonly object _refreshLock = new();
    private Dictionary<int, IReadOnlyList<string>> _servicesByPid = [];
    private long _lastRefreshTick;

    public ScmServiceResolver()
    {
        Refresh();
    }

    public IReadOnlyList<string> GetServiceNames(int processId)
    {
        var snapshot = Volatile.Read(ref _servicesByPid);
        if (snapshot.TryGetValue(processId, out var names))
        {
            return names;
        }

        // Rate-limited refresh on cache miss so newly started services are picked up without hammering SCM.
        if (Environment.TickCount64 - Interlocked.Read(ref _lastRefreshTick) >= (long)MinRefreshInterval.TotalMilliseconds)
        {
            Refresh();
            snapshot = Volatile.Read(ref _servicesByPid);
            if (snapshot.TryGetValue(processId, out names))
            {
                return names;
            }
        }

        return [];
    }

    public void Refresh()
    {
        lock (_refreshLock)
        {
            Interlocked.Exchange(ref _lastRefreshTick, Environment.TickCount64);
            var map = new Dictionary<int, List<string>>();

            var scm = OpenSCManagerW(null, null, ScManagerEnumerateService);
            if (scm == IntPtr.Zero)
            {
                return;
            }

            try
            {
                uint bytesNeeded = 0;
                uint servicesReturned = 0;
                uint resumeHandle = 0;

                EnumServicesStatusExW(
                    scm,
                    ScEnumProcessInfo,
                    ServiceWin32,
                    ServiceActive,
                    IntPtr.Zero,
                    0,
                    out bytesNeeded,
                    out servicesReturned,
                    ref resumeHandle,
                    null);

                if (bytesNeeded == 0)
                {
                    return;
                }

                var buffer = Marshal.AllocHGlobal((int)bytesNeeded);
                try
                {
                    if (!EnumServicesStatusExW(
                        scm,
                        ScEnumProcessInfo,
                        ServiceWin32,
                        ServiceActive,
                        buffer,
                        bytesNeeded,
                        out bytesNeeded,
                        out servicesReturned,
                        ref resumeHandle,
                        null))
                    {
                        return;
                    }

                    var structSize = Marshal.SizeOf<EnumServiceStatusProcess>();
                    for (var i = 0; i < servicesReturned; i++)
                    {
                        var ptr = IntPtr.Add(buffer, i * structSize);
                        var info = Marshal.PtrToStructure<EnumServiceStatusProcess>(ptr);
                        var pid = (int)info.ServiceStatusProcess.ProcessId;
                        if (pid <= 0)
                        {
                            continue;
                        }

                        var serviceName = info.ServiceName ?? string.Empty;
                        var displayName = info.DisplayName ?? string.Empty;
                        var label = FormatServiceLabel(displayName, serviceName);
                        if (label.Length == 0)
                        {
                            continue;
                        }

                        if (!map.TryGetValue(pid, out var list))
                        {
                            list = [];
                            map[pid] = list;
                        }

                        if (!list.Contains(label, StringComparer.OrdinalIgnoreCase))
                        {
                            list.Add(label);
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseServiceHandle(scm);
            }

            var frozen = new Dictionary<int, IReadOnlyList<string>>(map.Count);
            foreach (var (pid, list) in map)
            {
                list.Sort(StringComparer.OrdinalIgnoreCase);
                frozen[pid] = list.ToArray();
            }

            Volatile.Write(ref _servicesByPid, frozen);
        }
    }

    private static string FormatServiceLabel(string displayName, string serviceName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return serviceName.Trim();
        }

        if (string.IsNullOrWhiteSpace(serviceName)
            || string.Equals(displayName.Trim(), serviceName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return displayName.Trim();
        }

        return $"{displayName.Trim()} ({serviceName.Trim()})";
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumServicesStatusExW(
        IntPtr scManager,
        int infoLevel,
        uint serviceType,
        uint serviceState,
        IntPtr services,
        uint bufSize,
        out uint bytesNeeded,
        out uint servicesReturned,
        ref uint resumeHandle,
        string? groupName);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr scObject);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct EnumServiceStatusProcess
    {
        public string? ServiceName;
        public string? DisplayName;
        public ServiceStatusProcess ServiceStatusProcess;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }
}
