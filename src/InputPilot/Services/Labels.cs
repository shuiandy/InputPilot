using System.Diagnostics;
using System.Globalization;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Input;

namespace InputPilot.Services;

public static class Labels
{
    /// <summary>What the user can choose from: the states of the installed keyboards.</summary>
    public static IReadOnlyList<InputState> States => InputStates.Installed();

    /// <summary>What new rules start with.</summary>
    public static InputState Suggested(InputState wanted) => States is var states && states.Any(s => s.Meets(wanted)) ? states.First(s => s.Meets(wanted)) : states.FirstOrDefault();

    /// <summary>The choices for an existing rule, which may name a keyboard that has been removed since.</summary>
    public static IReadOnlyList<InputState> StatesWith(InputState current, bool optional = false) =>
        [.. (optional ? [InputState.Unknown] : Array.Empty<InputState>()), .. States.Append(current).Where(s => s != InputState.Unknown).Distinct()];

    public static List<string> Names(IEnumerable<InputState> states) => [.. states.Select(s => s == InputState.Unknown ? "不指定" : Of(s))];

    /// <summary>Named after what is installed, e.g. 微信输入法 中文.</summary>
    public static string Of(InputState state)
    {
        if (state.Method() is { } id)
        {
            string name = InputMethods.Name(id) ?? "未知输入法";
            if (state.General() is InputState.Chinese or InputState.English) name += Mode(state);
            return InputMethods.Enabled().Any(m => m.Id == id) ? name : name + "（未启用）";
        }
        return state switch
        {
            InputState.Unknown => "无法识别",
            InputState.Chinese or InputState.English => MethodFor(0x04) + Mode(state),
            InputState.EnglishKeyboard => KeyboardName(ImeController.Layouts().Select(l => (int)(l & 0xFFFF)).FirstOrDefault(l => (l & 0x3FF) == 0x09, 0x09)),
            _ => MethodFor(state.Language() ?? 0) ?? KeyboardName(state.Language() ?? 0),
        };
    }

    private static string Mode(InputState state) => state.General() == InputState.Chinese ? " 中文" : " 英文";

    /// <summary>What Windows has installed, for the user to check.</summary>
    public static string Detected()
    {
        var methods = InputMethods.Enabled();
        var keyboards = ImeController.Layouts().Select(l => (int)(l & 0xFFFF)).Distinct().Where(l => methods.All(m => m.Id.Language != l)).Select(KeyboardName);
        return string.Join("、", methods.Select(m => m.Name).Concat(keyboards));
    }

    /// <summary>The name of a language's input method. With several, a rule for just the language keeps the one in use.</summary>
    private static string? MethodFor(int language)
    {
        var methods = InputMethods.Enabled().Where(m => language == 0x04 ? (m.Id.Language & 0x3FF) == 0x04 : m.Id.Language == language).ToList();
        return methods.Count switch { 0 => language == 0x04 ? "中文输入法" : null, 1 => methods[0].Name, _ => "当前输入法" };
    }

    /// <summary>The input method a state belongs to; null for a plain keyboard, or when several could be meant.</summary>
    public static MethodId? MethodOf(InputState state)
    {
        if (state.Method() is { } id) return id;
        int? language = state is InputState.Chinese or InputState.English ? 0x04 : state.Language();
        var methods = InputMethods.Enabled().Where(m => language == 0x04 ? (m.Id.Language & 0x3FF) == 0x04 : m.Id.Language == language).ToList();
        return methods.Count == 1 ? methods[0].Id : null;
    }

    private static string KeyboardName(int language) => (Culture(language)?.DisplayName ?? $"0x{language:X4}") + "键盘";

    /// <summary>What fits on the badge.</summary>
    public static string Short(InputState state) => state.General() switch
    {
        InputState.Chinese => "中",
        InputState.English => "英",
        InputState.EnglishKeyboard => "EN",
        _ => Culture(state.General().Language() ?? 0)?.TwoLetterISOLanguageName.ToUpperInvariant() ?? "?",
    };

    /// <summary>What the badge says about a state: the user's own text, else what the settings ask for.</summary>
    public static string Badge(InputState state, AppConfig config) => IndicatorPalette.TextOf(state, config) ?? Usual(state, config.IndicatorContent);

    /// <summary>What the badge says when the user did not write a text.</summary>
    public static string Usual(InputState state, IndicatorContent content) => content switch
    {
        IndicatorContent.Name => Of(state),
        IndicatorContent.ShortAndName => $"{Short(state)} {NameOnly(state)}",
        _ => Short(state),
    };

    /// <summary>The name without the mode, which the short form next to it already tells.</summary>
    private static string NameOnly(InputState state)
    {
        string name = Of(state);
        return state.General() is InputState.Chinese or InputState.English && name.EndsWith(Mode(state), StringComparison.Ordinal) ? name[..^Mode(state).Length] : name;
    }

    private static CultureInfo? Culture(int language)
    {
        if (language == 0) return null;
        try { return CultureInfo.GetCultureInfo(language); }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>"RCtrl x2" becomes 双击右 Ctrl; combinations stay as they are.</summary>
    public static string Keys(string keys)
    {
        if (ModifierTap.Parse(keys) is not { } tap) return keys;
        string names = string.Join(" + ", (tap with { Twice = false }).ToString().Split('+').Select(k => (k[0] == 'L' ? "左 " : "右 ") + k[1..]));
        return (tap.Twice ? "双击" : "单按") + names;
    }

    public static string ProgramName(string? path, string process)
    {
        try
        {
            if (path is not null && FileVersionInfo.GetVersionInfo(path).FileDescription is { } name
                && !string.IsNullOrWhiteSpace(name)) return name.Trim();
        }
        catch (FileNotFoundException) { }
        return Path.GetFileNameWithoutExtension(process);
    }
}
