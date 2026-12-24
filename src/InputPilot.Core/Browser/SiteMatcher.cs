using System.Net;
using InputPilot.Core.Config;

namespace InputPilot.Core.Browser;

public static class SiteMatcher
{
    /// <summary>Turns address-bar text into "host/path". Returns null for searches and internal pages.</summary>
    public static string? Normalize(string? address)
    {
        address = address?.Trim();
        if (string.IsNullOrEmpty(address) || address.Any(char.IsWhiteSpace)) return null;
        if (!address.Contains("://")) address = "https://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        string host = uri.IdnHost.ToLowerInvariant();
        bool plausible = host == "localhost" || host.Contains('.') || IPAddress.TryParse(host.Trim('[', ']'), out _);
        return plausible ? host + uri.AbsolutePath.TrimEnd('/') : null;
    }

    public static string Host(string site) => site.Split('/', 2)[0];

    /// <summary>Cleans up what a user types into the rule box, e.g. a pasted URL or "*.example.com".</summary>
    public static string? NormalizePattern(string? text) =>
        Normalize(text?.Trim().Replace("*.", "", StringComparison.Ordinal));

    /// <summary>The most specific rule wins: longest host first, then longest path.</summary>
    public static SiteRule? Match(IEnumerable<SiteRule> rules, string? site) =>
        site is null ? null : rules.Where(r => Matches(r.Pattern, site)).MaxBy(r => (Host(r.Pattern).Length, r.Pattern.Length));

    private static bool Matches(string pattern, string site)
    {
        string wantedHost = Host(pattern), host = Host(site);
        if (!host.Equals(wantedHost, StringComparison.OrdinalIgnoreCase)
            && !host.EndsWith("." + wantedHost, StringComparison.OrdinalIgnoreCase)) return false;
        string wantedPath = pattern[wantedHost.Length..], path = site[host.Length..];
        return wantedPath.Length == 0 || path.Equals(wantedPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(wantedPath + "/", StringComparison.OrdinalIgnoreCase);
    }
}
