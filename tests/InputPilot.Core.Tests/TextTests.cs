using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using InputPilot.Core.Config;
using InputPilot.Core.Languages;

namespace InputPilot.Core.Tests;

public class TextTests
{
    public static TheoryData<string> Codes => [.. Texts.Available.Select(l => l.Code)];

    [Theory]
    [InlineData("zh-CN", "zh-Hans")]
    [InlineData("zh-SG", "zh-Hans")]
    [InlineData("zh-TW", "zh-Hans")] // until there is a file for it
    [InlineData("en-CA", "en")]
    [InlineData("fr-FR", "en")]
    [InlineData("", "en")]
    public void Windows_language_finds_the_closest_file(string windows, string expected) =>
        Assert.Equal(expected, Texts.Match(CultureInfo.GetCultureInfo(windows)));

    [Theory, MemberData(nameof(Codes))]
    public void Every_language_has_the_same_texts_and_placeholders(string code)
    {
        var english = Texts.Load("en");
        var texts = Texts.Load(code);
        Assert.Equal(english.Keys.Order(), texts.Keys.Order());
        Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t.Value), t.Key));
        Assert.All(texts, t => Assert.Equal(Placeholders(english[t.Key]), Placeholders(t.Value)));
    }

    [Fact]
    public void The_interface_uses_exactly_the_texts_there_are()
    {
        var used = Sources().SelectMany(f => Regex.Matches(f.Text, @"Texts\.Get\(""([\w.]+)""|\{local:Text Key=([\w.]+)\}"))
            .Select(m => m.Groups[1].Value + m.Groups[2].Value).Append("language.name").Append("list.separator").ToHashSet();
        Assert.Equal(Texts.Load("en").Keys.Order(), used.Order());
    }

    [Fact]
    public void The_interface_has_no_chinese_of_its_own()
    {
        var found = Sources().SelectMany(f => f.Text.Split('\n').Select((line, i) => (Line: line, Where: $"{Path.GetFileName(f.Path)}:{i + 1}")))
            .Where(l => Regex.IsMatch(Regex.Replace(l.Line, @"(^|\s)//.*", ""), @"[\u3000-\u303F\u4E00-\u9FFF\uFF00-\uFFEF]")).Select(l => l.Where);
        Assert.Empty(found); // put it into src/InputPilot.Core/Languages/*.json
    }

    [Fact]
    public void Choosing_a_language_wins_over_windows_and_an_unknown_one_does_not()
    {
        var chinese = CultureInfo.GetCultureInfo("zh-CN");
        try
        {
            Texts.Use("en", chinese);
            Assert.Equal("Switch to A", Texts.Get("shortcut.switchTo", "A"));
            Texts.Use("xx", chinese);
            Assert.Equal("切到A", Texts.Get("shortcut.switchTo", "A"));
            Assert.Equal("no.such.text", Texts.Get("no.such.text"));
        }
        finally { Texts.Use("en", chinese); }
    }

    [Fact]
    public void Language_is_saved_and_older_settings_follow_windows()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "config.json"), """{"Enabled":false}""");
            var store = new ConfigStore(folder);
            Assert.Equal("", store.Current.Language);
            store.Update(c => c with { Language = "en" });
            Assert.Equal("en", new ConfigStore(folder).Current.Language);
        }
        finally { Directory.Delete(folder, true); }
    }

    private static string Placeholders(string text) => string.Join(",", Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Distinct().Order());

    private static IEnumerable<(string Path, string Text)> Sources([CallerFilePath] string here = "")
    {
        string app = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "InputPilot"));
        return Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".cs") || f.EndsWith(".xaml")).Select(f => (f, File.ReadAllText(f)));
    }
}
