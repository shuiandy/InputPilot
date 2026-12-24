using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace InputPilot.Core.Languages;

/// <summary>
/// What the user reads. Each language is one JSON file next to this one, named after its culture ("zh-Hans.json").
/// Adding a file adds the language; a text it lacks is shown in English.
/// </summary>
public static class Texts
{
    private const string Fallback = "en";
    private static readonly Assembly Source = typeof(Texts).Assembly;
    private static readonly string[] Codes = [.. Source.GetManifestResourceNames().Where(n => n.StartsWith("Languages.") && n.EndsWith(".json"))
        .Select(n => n["Languages.".Length..^".json".Length]).Order(StringComparer.Ordinal)];
    private static readonly Dictionary<string, string> English = Load(Fallback);
    private static volatile Table _current = new(Fallback, English);

    private sealed record Table(string Code, Dictionary<string, string> Texts);

    /// <summary>The languages to choose from, each under its own name.</summary>
    public static IReadOnlyList<(string Code, string Name)> Available { get; } = [.. Codes.Select(c => (c, Load(c)["language.name"]))];

    public static string Current => _current.Code;

    /// <param name="chosen">From the settings. Empty, or a language there is no file for, means the one Windows uses.</param>
    public static void Use(string chosen, CultureInfo windows)
    {
        string code = Codes.FirstOrDefault(c => c.Equals(chosen, StringComparison.OrdinalIgnoreCase)) ?? Match(windows);
        if (code != _current.Code) _current = new Table(code, Load(code));
    }

    public static string Get(string key) =>
        _current.Texts.TryGetValue(key, out string? text) || English.TryGetValue(key, out text) ? text : key;

    public static string Get(string key, params object?[] values) => string.Format(CultureInfo.CurrentCulture, Get(key), values);

    public static string List(IEnumerable<string> items) => string.Join(Get("list.separator"), items);

    /// <summary>zh-CN finds zh-Hans through its parents; zh-TW finds it as the same language in another script.</summary>
    internal static string Match(CultureInfo wanted)
    {
        for (var c = wanted; c.Name.Length > 0; c = c.Parent)
            if (Codes.FirstOrDefault(code => code.Equals(c.Name, StringComparison.OrdinalIgnoreCase)) is { } found) return found;
        return Codes.FirstOrDefault(c => c.Split('-')[0] == wanted.TwoLetterISOLanguageName) ?? Fallback;
    }

    internal static Dictionary<string, string> Load(string code)
    {
        using var file = Source.GetManifestResourceStream($"Languages.{code}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(file)!;
    }
}
