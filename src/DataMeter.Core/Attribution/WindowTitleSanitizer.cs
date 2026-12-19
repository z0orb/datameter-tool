using System.Text;
using System.Text.RegularExpressions;
using DataMeter.Core.Models;

namespace DataMeter.Core.Attribution;

public static partial class WindowTitleSanitizer
{
    public const int MaxLength = 120;
    public const string RedactedBrowserLabel = "[Redacted Browser Window]";

    private static readonly string[] BrowserSuffixes =
    [
        " - Thorium",
        " - Google Chrome",
        " - Microsoft Edge",
        " - Mozilla Firefox",
        " - Brave",
        " - Opera",
        " - Vivaldi",
        " - Chromium",
    ];

    private static readonly string[] PrivateIndicators =
    [
        "InPrivate",
        "Incognito",
        "Private Browsing",
    ];

    public static string Sanitize(
        string? rawTitle,
        WindowTitlePrivacyMode privacyMode = WindowTitlePrivacyMode.Full,
        bool isBrowser = false)
    {
        if (privacyMode == WindowTitlePrivacyMode.AppNameOnly || string.IsNullOrWhiteSpace(rawTitle))
        {
            return string.Empty;
        }

        var normalized = NormalizeWhitespaceAndControlChars(rawTitle);
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        var hadBrowserSuffix = false;
        normalized = EdgeMorePagesRegex().Replace(normalized, string.Empty);

        foreach (var suffix in BrowserSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized[..^suffix.Length].TrimEnd();
                hadBrowserSuffix = true;
                break;
            }
        }

        var isPrivateWindow = false;
        foreach (var indicator in PrivateIndicators)
        {
            if (normalized.Contains(indicator, StringComparison.OrdinalIgnoreCase))
            {
                isPrivateWindow = true;
                break;
            }
        }

        if (privacyMode == WindowTitlePrivacyMode.RedactBrowserTitles
            && (isBrowser || hadBrowserSuffix || isPrivateWindow))
        {
            return RedactedBrowserLabel;
        }

        if (normalized.Length > MaxLength)
        {
            return string.Concat(normalized.AsSpan(0, MaxLength - 1).TrimEnd(), "…");
        }

        return normalized;
    }

    private static string NormalizeWhitespaceAndControlChars(string input)
    {
        var sb = new StringBuilder(input.Length);
        var lastWasSpace = true;

        foreach (var ch in input)
        {
            if (ch is '\u200B' or '\uFEFF')
            {
                continue;
            }

            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            sb.Append(ch);
            lastWasSpace = false;
        }

        return sb.ToString().Trim();
    }

    [GeneratedRegex(@"\s+and\s+\d+\s+more\s+pages?(?=\s*-\s*Microsoft\s+Edge$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EdgeMorePagesRegex();
}
