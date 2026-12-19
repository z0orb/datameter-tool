using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Tests;

public sealed class WindowTitleSanitizerTests
{
    [Fact]
    public void Sanitize_StripsBrowserSuffixAndCollapsesWhitespace()
    {
        var result = WindowTitleSanitizer.Sanitize("  r/pathofexile2\u200B  -  Reddit\t- Thorium  ");
        Assert.Equal("r/pathofexile2 - Reddit", result);
    }

    [Fact]
    public void Sanitize_StripsEdgeMorePagesSuffix()
    {
        var result = WindowTitleSanitizer.Sanitize("YouTube and 4 more pages - Microsoft Edge");
        Assert.Equal("YouTube", result);
    }

    [Fact]
    public void Sanitize_TruncatesLongTitleToMaxLength()
    {
        var raw = new string('A', 200);
        var result = WindowTitleSanitizer.Sanitize(raw);

        Assert.Equal(WindowTitleSanitizer.MaxLength, result.Length);
        Assert.EndsWith("…", result);
    }

    [Fact]
    public void Sanitize_RedactsBrowserTitlesWhenPrivacyModeEnabled()
    {
        Assert.Equal(
            WindowTitleSanitizer.RedactedBrowserLabel,
            WindowTitleSanitizer.Sanitize("Private Tab - Google Chrome", WindowTitlePrivacyMode.RedactBrowserTitles));

        Assert.Equal(
            WindowTitleSanitizer.RedactedBrowserLabel,
            WindowTitleSanitizer.Sanitize("Some page", WindowTitlePrivacyMode.RedactBrowserTitles, isBrowser: true));

        Assert.Equal(
            "Path of Exile 2",
            WindowTitleSanitizer.Sanitize("Path of Exile 2", WindowTitlePrivacyMode.RedactBrowserTitles, isBrowser: false));
    }

    [Fact]
    public void Sanitize_ReturnsEmptyForAppNameOnlyMode()
    {
        Assert.Equal(
            string.Empty,
            WindowTitleSanitizer.Sanitize("Discord - Voice", WindowTitlePrivacyMode.AppNameOnly));
    }
}
