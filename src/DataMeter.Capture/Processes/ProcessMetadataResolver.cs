using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Models;

namespace DataMeter.Capture.Processes;

public sealed class ProcessMetadataResolver : IProcessMetadataResolver
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private readonly IServiceResolver _serviceResolver;
    private readonly ConcurrentDictionary<(int Pid, long StartTimeTicks), ProcessMetadata> _cache = new();
    private readonly ConcurrentDictionary<string, string> _displayNameByPath = new(StringComparer.OrdinalIgnoreCase);

    public ProcessMetadataResolver(IServiceResolver serviceResolver)
    {
        ArgumentNullException.ThrowIfNull(serviceResolver);
        _serviceResolver = serviceResolver;
    }

    public ProcessMetadata Resolve(int processId, long startTimeTicks, string? fallbackImageName = null)
    {
        if (processId == 0)
        {
            return new ProcessMetadata(0, 0, string.Empty, "System Idle", "System Idle", false, []);
        }

        if (processId == 4)
        {
            return new ProcessMetadata(4, 0, string.Empty, "System", "System", false, []);
        }

        var cacheKey = (processId, startTimeTicks);
        if (_cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var (exePath, nativeStartTicks) = QueryProcessImageAndStartTime(processId);
        var effectivePath = !string.IsNullOrWhiteSpace(exePath) ? exePath : (fallbackImageName ?? string.Empty);
        var processName = !string.IsNullOrWhiteSpace(effectivePath)
            ? Path.GetFileNameWithoutExtension(effectivePath)
            : $"PID {processId}";

        var serviceNames = _serviceResolver.GetServiceNames(processId);
        var isServiceHost = serviceNames.Count > 0
            || string.Equals(processName, "svchost", StringComparison.OrdinalIgnoreCase);

        string displayName;
        if (isServiceHost && serviceNames.Count > 0)
        {
            displayName = string.Join(", ", serviceNames);
        }
        else if (!string.IsNullOrWhiteSpace(exePath))
        {
            displayName = ResolveDisplayName(exePath, processName);
        }
        else
        {
            displayName = processName;
        }

        var resolved = new ProcessMetadata(
            processId,
            startTimeTicks != 0 ? startTimeTicks : nativeStartTicks,
            exePath,
            processName,
            displayName,
            isServiceHost,
            serviceNames);

        _cache[cacheKey] = resolved;
        return resolved;
    }

    public void Evict(int processId)
    {
        foreach (var key in _cache.Keys)
        {
            if (key.Pid == processId)
            {
                _cache.TryRemove(key, out _);
            }
        }
    }

    private string ResolveDisplayName(string executablePath, string fallbackName)
    {
        return _displayNameByPath.GetOrAdd(executablePath, static (path, fallback) =>
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                if (!string.IsNullOrWhiteSpace(info.FileDescription))
                {
                    return info.FileDescription.Trim();
                }

                if (!string.IsNullOrWhiteSpace(info.ProductName))
                {
                    return info.ProductName.Trim();
                }
            }
            catch
            {
                // Ignore version-info read failures on protected executables.
            }

            return fallback;
        }, fallbackName);
    }

    private static (string ExePath, long StartTimeTicks) QueryProcessImageAndStartTime(int processId)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
        {
            return (string.Empty, 0);
        }

        try
        {
            var sb = new StringBuilder(1024);
            var size = (uint)sb.Capacity;
            var path = QueryFullProcessImageNameW(handle, 0, sb, ref size)
                ? sb.ToString()
                : string.Empty;

            long startTicks = 0;
            if (GetProcessTimes(handle, out var creationTime, out _, out _, out _))
            {
                var fileTime = ((long)creationTime.HighDateTime << 32) | (uint)creationTime.LowDateTime;
                if (fileTime > 0)
                {
                    startTicks = DateTime.FromFileTimeUtc(fileTime).Ticks;
                }
            }

            return (path, startTicks);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr process,
        uint flags,
        StringBuilder exeName,
        ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(
        IntPtr process,
        out FileTime creationTime,
        out FileTime exitTime,
        out FileTime kernelTime,
        out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public int LowDateTime;
        public int HighDateTime;
    }
}
