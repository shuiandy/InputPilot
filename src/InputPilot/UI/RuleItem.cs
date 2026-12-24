using System.Runtime.InteropServices.WindowsRuntime;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Languages;
using InputPilot.Services;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace InputPilot.UI;

/// <summary>One row in a rule list. Choosing another state saves immediately.</summary>
public class RuleItem(string key, string title, string detail, InputState state, Action<InputState?> save, bool forProgram = false)
{
    private readonly IReadOnlyList<InputState> _states = Labels.StatesWith(state, forProgram);
    private int _index = Labels.StatesWith(state, forProgram).ToList().IndexOf(state);

    public string Key => key;
    public string Title => title;
    public string Detail => detail;
    public IconElement? Icon { get; init; }
    public IReadOnlyList<string> States => Labels.Names(_states);

    public int StateIndex
    {
        get => _index;
        set
        {
            if (value < 0 || value == _index) return;
            _index = value;
            save(_states[value]);
        }
    }

    public void Remove() => save(null);
}

/// <summary>A rule that can be switched off without deleting it.</summary>
public sealed class SwitchableRuleItem(string key, string detail, InputState state, bool enabled, Action<InputState?> save, Action<bool> enable)
    : RuleItem(key, key, detail, state, save)
{
    private bool _enabled = enabled;
    public bool Enabled { get => _enabled; set { if (value != _enabled) enable(_enabled = value); } }
    public string SwitchName => Texts.Get("common.enableRule", Key);
}

public sealed class AppRuleItem(AppRule rule, ConfigStore config)
    : RuleItem(rule.Process, rule.Name, rule.Process, rule.State, s => config.SetAppRule(rule.Process, rule.Name, s), forProgram: true)
{
    public bool? EnglishPunctuation
    {
        get => rule.EnglishPunctuation;
        set => config.SetAppPunctuation(rule.Process, rule.Name, value == true);
    }

    public bool? HideIndicator
    {
        get => rule.HideIndicator;
        set => config.SetAppIndicator(rule.Process, rule.Name, value == true);
    }
}

public static class ProgramIcon
{
    private static readonly Dictionary<string, BitmapImage?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A new element each time, because an element can only sit in one place. Call on the UI thread.</summary>
    public static IconElement Create(string? path) =>
        Load(path) is { } image ? new ImageIcon { Source = image } : new FontIcon { Glyph = "\uE737" };

    private static BitmapImage? Load(string? path)
    {
        if (path is null) return null;
        if (Cache.TryGetValue(path, out var known)) return known;
        BitmapImage? image = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is not null)
            {
                using var bitmap = icon.ToBitmap();
                var stream = new MemoryStream();
                bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                stream.Position = 0;
                image = new BitmapImage();
                _ = image.SetSourceAsync(stream.AsRandomAccessStream());
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        return Cache[path] = image;
    }
}
