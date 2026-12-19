using System.Globalization;
using DataMeter.Core.Models;

namespace DataMeter.Core.Formatting;

public static class ByteFormatter
{
    private static readonly string[] DecimalUnits = ["B", "KB", "MB", "GB", "TB"];
    private static readonly string[] BinaryUnits = ["B", "KiB", "MiB", "GiB", "TiB"];

    public static string FormatBytes(long bytes, ByteUnitMode mode = ByteUnitMode.Decimal)
    {
        var isNegative = bytes < 0;
        var absValue = isNegative ? -((double)bytes) : bytes;

        var step = mode == ByteUnitMode.Decimal ? 1000.0 : 1024.0;
        var units = mode == ByteUnitMode.Decimal ? DecimalUnits : BinaryUnits;

        var unitIndex = 0;
        while (absValue >= step && unitIndex < units.Length - 1)
        {
            absValue /= step;
            unitIndex++;
        }

        var prefix = isNegative ? "-" : string.Empty;
        if (unitIndex == 0)
        {
            return $"{prefix}{absValue.ToString("0", CultureInfo.InvariantCulture)} {units[unitIndex]}";
        }

        var format = absValue >= 10 ? "0.0" : "0.00";
        return $"{prefix}{absValue.ToString(format, CultureInfo.InvariantCulture)} {units[unitIndex]}";
    }

    public static string FormatRate(long bytesPerSecond, ByteUnitMode mode = ByteUnitMode.Decimal)
    {
        return $"{FormatBytes(bytesPerSecond, mode)}/s";
    }
}
