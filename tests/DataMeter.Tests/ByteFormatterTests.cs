using DataMeter.Core.Formatting;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public class ByteFormatterTests
{
    [Theory]
    [InlineData(0, ByteUnitMode.Decimal, "0 B")]
    [InlineData(512, ByteUnitMode.Decimal, "512 B")]
    [InlineData(1_500, ByteUnitMode.Decimal, "1.50 KB")]
    [InlineData(12_345_678, ByteUnitMode.Decimal, "12.3 MB")]
    [InlineData(1_250_000_000, ByteUnitMode.Decimal, "1.25 GB")]
    [InlineData(1_048_576, ByteUnitMode.Binary, "1.00 MiB")]
    [InlineData(10_485_760, ByteUnitMode.Binary, "10.0 MiB")]
    public void FormatBytes_FormatsDecimalAndBinaryUnits(long bytes, ByteUnitMode mode, string expected)
    {
        Assert.Equal(expected, ByteFormatter.FormatBytes(bytes, mode));
    }

    [Fact]
    public void FormatRate_AppendsPerSecondSuffix()
    {
        Assert.Equal("2.50 MB/s", ByteFormatter.FormatRate(2_500_000, ByteUnitMode.Decimal));
    }
}
