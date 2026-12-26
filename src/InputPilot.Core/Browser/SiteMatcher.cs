using System.Net;
using System.Text.RegularExpressions;
using InputPilot.Core.Config;

namespace InputPilot.Core.Browser;

public static class SiteMatcher
{
    /// <summary>Turns address-bar text into "host/path", optionally with "?query". Returns null for searches and internal pages.</summary>
    public static string? Normalize(string? address, bool query = false)
    {
        address = address?.Trim();
        if (string.IsNullOrEmpty(address) || address.Any(char.IsWhiteSpace)) return null;
        if (!address.Contains("://")) address = "https://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        string host = uri.IdnHost.ToLowerInvariant();
        bool plausible = host == "localhost" || host.Contains('.') || IPAddress.TryParse(host.Trim('[', ']'), out _);
        return plausible ? host + uri.AbsolutePath.TrimEnd('/') + (query ? uri.Query : "") : null;
    }

    public static string Host(string site) => site.Split(['/', '?'], 2)[0];

    /// <summary>Cleans up what a user types into the rule box, e.g. a pasted URL or "*.example.com".</summary>
    public static string? NormalizePattern(string? text)
    {
        text = text?.Trim();
        if (text is null) return null;
        // Only in front of the host: a path may contain the same characters.
        int scheme = text.IndexOf("://", StringComparison.Ordinal), host = scheme < 0 ? 0 : scheme + 3;
        return Normalize(string.CompareOrdinal(text, host, "*.", 0, 2) == 0 ? text.Remove(host, 2) : text);
    }

    /// <summary>
    /// The first matching expression wins, then the most specific rule: longest host, longest path, and one
    /// that excludes subdomains before one that includes them.
    /// </summary>
    public static SiteRule? Match(IEnumerable<SiteRule> rules, string? site)
    {
        if (site is null) return null;
        var matching = rules.Where(r => r.Enabled && Matches(r, site)).ToList();
        return matching.FirstOrDefault(r => r.Kind == SiteRuleKind.Regex)
            ?? matching.MaxBy(r => (Host(r.Pattern).Length, r.Pattern.Length, r.Kind == SiteRuleKind.ExactHost));
    }

    public static bool IsValidRegex(string pattern)
    {
        try { _ = new Regex(pattern); return pattern.Length > 0; }
        catch (ArgumentException) { return false; }
    }

    private static bool Matches(SiteRule rule, string site)
    {
        if (rule.Kind == SiteRuleKind.Regex)
        {
            try { return Regex.IsMatch(site, rule.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)); }
            catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException) { return false; }
        }
        string pattern = rule.Pattern;
        site = site.Split('?', 2)[0];
        if (rule.Kind == SiteRuleKind.ExactHost && !Host(site).Equals(Host(pattern), StringComparison.OrdinalIgnoreCase)) return false;
        string wantedHost = Host(pattern), host = Host(site);
        if (!host.Equals(wantedHost, StringComparison.OrdinalIgnoreCase)
            && !host.EndsWith("." + wantedHost, StringComparison.OrdinalIgnoreCase)) return false;
        string wantedPath = pattern[wantedHost.Length..], path = site[host.Length..];
        return wantedPath.Length == 0 || path.Equals(wantedPath, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(wantedPath + "/", StringComparison.OrdinalIgnoreCase);
    }
}
