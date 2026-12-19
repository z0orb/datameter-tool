using DataMeter.Core.Models;

namespace DataMeter.Core.Engine;

public static class ProcessGrouper
{
    public const string SystemAppKey = "system:kernel";
    public const string ServiceKeyPrefix = "service:";
    public const string ExecutableKeyPrefix = "exe:";
    public const string UnknownKeyPrefix = "unknown:";

    public static (string AppKey, string DisplayName, bool IsService, IReadOnlyList<string> ServiceNames) ResolveGroup(ProcessMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        if (metadata.ProcessId == 0)
        {
            return ("system:idle", "System Idle", false, []);
        }

        if (metadata.ProcessId == 4)
        {
            return (SystemAppKey, "System", false, []);
        }

        if (metadata.IsServiceHost && metadata.ServiceNames.Count > 0)
        {
            var sorted = metadata.ServiceNames
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static s => s, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (sorted.Length > 0)
            {
                var key = ServiceKeyPrefix + string.Join("|", sorted).ToLowerInvariant();
                var display = string.Join(", ", sorted);
                return (key, display, true, sorted);
            }
        }

        if (!string.IsNullOrWhiteSpace(metadata.ExecutablePath))
        {
            var normalizedPath = metadata.ExecutablePath.Trim().Replace('/', '\\').ToLowerInvariant();
            var display = !string.IsNullOrWhiteSpace(metadata.DisplayName)
                ? metadata.DisplayName
                : (!string.IsNullOrWhiteSpace(metadata.ProcessName) ? metadata.ProcessName : Path.GetFileNameWithoutExtension(metadata.ExecutablePath));
            return (ExecutableKeyPrefix + normalizedPath, display, false, []);
        }

        if (!string.IsNullOrWhiteSpace(metadata.ProcessName))
        {
            var normalizedName = metadata.ProcessName.Trim().ToLowerInvariant();
            return ($"{UnknownKeyPrefix}{normalizedName}", metadata.DisplayName.Length > 0 ? metadata.DisplayName : metadata.ProcessName, false, []);
        }

        return ($"{UnknownKeyPrefix}pid-{metadata.ProcessId}", $"Unknown (PID {metadata.ProcessId})", false, []);
    }
}
