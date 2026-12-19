using System.Net;
using DataMeter.Core.Models;

namespace DataMeter.Core.Attribution;

public static class DomainNormalizer
{
    public const string UnresolvedDomainKey = "__unresolved__";
    public const string UnresolvedDisplayLabel = "Unresolved (Direct IP / Browser DoH)";

    private static readonly (string Suffix, string LabelPrefix)[] DomainMappings =
    [
        ("v.redd.it", "Reddit Video"),
        ("i.redd.it", "Reddit Images"),
        ("preview.redd.it", "Reddit Images"),
        ("reddit.com", "Reddit"),
        ("redditmedia.com", "Reddit"),
        ("redditstatic.com", "Reddit"),
        ("discord.media", "Discord Media"),
        ("discord.com", "Discord"),
        ("discordapp.com", "Discord"),
        ("discordapp.net", "Discord"),
        ("discord.gg", "Discord"),
        ("googlevideo.com", "YouTube Video"),
        ("youtube.com", "YouTube"),
        ("ytimg.com", "YouTube"),
        ("ttvnw.net", "Twitch"),
        ("twitch.tv", "Twitch"),
        ("steamcontent.com", "Steam CDN"),
        ("steampowered.com", "Steam CDN"),
        ("steamstatic.com", "Steam CDN"),
        ("windowsupdate.com", "Windows Update / Delivery Optimization"),
        ("update.microsoft.com", "Windows Update / Delivery Optimization"),
        ("delivery.mp.microsoft.com", "Windows Update / Delivery Optimization"),
        ("do.dsp.mp.microsoft.com", "Windows Update / Delivery Optimization"),
        ("pathofexile.com", "Path of Exile"),
        ("riotgames.com", "Riot Games"),
        ("pvp.net", "Riot Games"),
        ("epicgames.com", "Epic Games"),
        ("netflix.com", "Netflix"),
        ("nflxvideo.net", "Netflix"),
        ("spotify.com", "Spotify"),
        ("scdn.co", "Spotify"),
    ];

    public static string? NormalizeDomain(string? rawDomain)
    {
        if (string.IsNullOrWhiteSpace(rawDomain))
        {
            return null;
        }

        var normalized = rawDomain.Trim().TrimEnd('.').ToLowerInvariant();
        if (normalized.Length == 0)
        {
            return null;
        }

        if (IPAddress.TryParse(normalized, out _))
        {
            return null;
        }

        if (normalized == "localhost"
            || normalized.EndsWith(".local", StringComparison.Ordinal)
            || normalized.EndsWith(".arpa", StringComparison.Ordinal))
        {
            return null;
        }

        return normalized;
    }

    public static string FormatDisplayLabel(string normalizedDomain)
    {
        if (string.IsNullOrWhiteSpace(normalizedDomain)
            || string.Equals(normalizedDomain, UnresolvedDomainKey, StringComparison.Ordinal))
        {
            return UnresolvedDisplayLabel;
        }

        var clean = normalizedDomain.Trim().TrimEnd('.').ToLowerInvariant();
        foreach (var (suffix, labelPrefix) in DomainMappings)
        {
            if (IsDomainMatch(clean, suffix))
            {
                return suffix == "v.redd.it" || suffix == "googlevideo.com"
                    ? $"{labelPrefix} ({suffix})"
                    : $"{labelPrefix} ({clean})";
            }
        }

        return clean;
    }

    public static bool IsVideoStreamingDomain(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return false;
        }

        var clean = domain.Trim().TrimEnd('.').ToLowerInvariant();
        return IsDomainMatch(clean, "googlevideo.com")
            || IsDomainMatch(clean, "ttvnw.net")
            || IsDomainMatch(clean, "twitch.tv")
            || IsDomainMatch(clean, "nflxvideo.net");
    }

    public static bool IsFeedOrBrowsingDomain(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
        {
            return false;
        }

        var clean = domain.Trim().TrimEnd('.').ToLowerInvariant();
        return IsDomainMatch(clean, "v.redd.it")
            || IsDomainMatch(clean, "i.redd.it")
            || IsDomainMatch(clean, "preview.redd.it")
            || IsDomainMatch(clean, "reddit.com")
            || IsDomainMatch(clean, "redditmedia.com")
            || IsDomainMatch(clean, "redditstatic.com");
    }

    public static IReadOnlyList<IpAddressKey> ParseQueryResults(string? queryResults)
    {
        if (string.IsNullOrWhiteSpace(queryResults))
        {
            return [];
        }

        var results = new List<IpAddressKey>();
        var seen = new HashSet<IpAddressKey>();

        var segments = queryResults.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var segment in segments)
        {
            if (segment.StartsWith("type:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (IPAddress.TryParse(segment, out var ip))
            {
                var key = IpAddressKey.FromIPAddress(ip);
                if (!key.IsUnspecified && seen.Add(key))
                {
                    results.Add(key);
                }
            }
        }

        return results;
    }

    private static bool IsDomainMatch(string domain, string suffix)
    {
        return string.Equals(domain, suffix, StringComparison.Ordinal)
            || (domain.Length > suffix.Length
                && domain.EndsWith(suffix, StringComparison.Ordinal)
                && domain[domain.Length - suffix.Length - 1] == '.');
    }
}
