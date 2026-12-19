using DataMeter.Core.Formatting;

namespace DataMeter.Tests;

public class DurationFormatterTests
{
    [Theory]
    [InlineData(-5, "00:00")]
    [InlineData(0, "00:00")]
    [InlineData(65, "01:05")]
    [InlineData(3661, "01:01:01")]
    public void FormatElapsed_FormatsMmSsOrHhMmSs(int seconds, string expected)
    {
        Assert.Equal(expected, DurationFormatter.FormatElapsed(seconds));
    }
}
