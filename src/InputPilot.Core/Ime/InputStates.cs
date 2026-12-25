using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using InputPilot.Core.Config;

namespace InputPilot.Core.Ime;

/// <summary>
/// Besides the three named states there are those of each other installed keyboard (its language id with a marker
/// bit, for Japanese and Korean also the mode) and, where a language has several input methods, one for each method
/// and mode. The latter are numbered in
/// the order they turn up, so a number means nothing outside this process; settings store <see cref="Text"/>.
/// </summary>
public static class InputStates
{
    private const int OtherLanguage = 0x10000, SpecificMethod = 0x20000, ModeShift = 18;
    private const string LanguagePrefix = "Language:", MethodPrefix = "Method:";
    private static readonly Lock Gate = new();
    private static readonly List<MethodId> Known = [];

    /// <summary>Whether the input methods of a language have an English mode besides their own script.</summary>
    public static bool HasModes(int language) => (language & 0x3FF) is 0x04 or 0x11 or 0x12;

    /// <param name="mode">For Japanese and Korean, Chinese means their own script; Unknown means any mode.</param>
    public static InputState ForLanguage(int language, InputState mode = InputState.Unknown) =>
        (InputState)(OtherLanguage | language | ((int)mode << ModeShift));

    /// <param name="mode">Chinese, which also stands for kana and Hangul, or English; Unknown means any mode.</param>
    public static InputState ForMethod(MethodId id, InputState mode)
    {
        lock (Gate)
        {
            int index = Known.IndexOf(id);
            if (index < 0) { index = Known.Count; Known.Add(id); }
            return (InputState)(SpecificMethod | (index << 2) | (int)mode);
        }
    }

    /// <summary>The Windows language id of a state that stands for another keyboard, else null.</summary>
    public static int? Language(this InputState state) => ((int)state & OtherLanguage) != 0 ? (int)state & 0xFFFF : null;

    /// <summary>The input method a state insists on, else null.</summary>
    public static MethodId? Method(this InputState state)
    {
        if (((int)state & SpecificMethod) == 0) return null;
        lock (Gate) return Known[((int)state & 0xFFFF) >> 2];
    }

    /// <summary>Chinese for a language's own script, whichever it is, English for its English mode, else Unknown.</summary>
    public static InputState Mode(this InputState state) => ((int)state & SpecificMethod) != 0 ? (InputState)((int)state & 3)
        : ((int)state & OtherLanguage) != 0 ? (InputState)((int)state >> ModeShift)
        : state is InputState.Chinese or InputState.English ? state : InputState.Unknown;

    /// <summary>The state without the choice of input method.</summary>
    public static InputState General(this InputState state) => state.Method() is not { } id ? state
        : (id.Language & 0x3FF) == 0x04 && state.Mode() is not InputState.Unknown and var mode ? mode : ForLanguage(id.Language, state.Mode());

    /// <summary>The state without the choice of mode.</summary>
    public static InputState AnyMode(this InputState state) => state.Method() is { } id ? ForMethod(id, InputState.Unknown)
        : state.Language() is { } language ? ForLanguage(language) : state;

    /// <summary>The state and the wider ones whose colors and text it takes over, most specific first.</summary>
    public static IEnumerable<InputState> Scopes(this InputState state) => new[] { state, state.General(), state.General().AnyMode() }.Distinct();

    /// <summary>
    /// A wish for "Chinese" is met by any Chinese input method; one for a certain method only by that one. One that
    /// names no mode, as settings from before the modes of Japanese and Korean do, is met by every mode.
    /// </summary>
    public static bool Meets(this InputState state, InputState wanted) => state.AnyMode() == wanted || state.Scopes().Contains(wanted);

    // General and previously configured states must stay visible as the set of installed methods changes.
    public static IReadOnlyList<InputState> CycleOptions(IEnumerable<InputState> installed, IEnumerable<InputState> saved) =>
        [.. installed.SelectMany(s => new[] { s.General(), s }).Concat(saved).Distinct()];

    public static IReadOnlyList<InputState> ChangeCycle(IReadOnlyList<InputState> cycle, InputState state, bool include) =>
        include ? [.. cycle.Where(s => !s.Meets(state) && !state.Meets(s)), state] : [.. cycle.Where(s => s != state)];

    /// <summary>The states the user can switch to with what is installed now.</summary>
    public static IReadOnlyList<InputState> Installed() => For(ImeController.Layouts().Select(l => (int)(l & 0xFFFF)), InputMethods.Choices);

    public static IReadOnlyList<InputState> For(IEnumerable<int> languages, Func<int, IReadOnlyList<InputMethod>>? choices = null)
    {
        return [.. languages.OrderBy(l => (l & 0x3FF) switch { 0x04 => 0, 0x09 => 1, _ => 2 }).SelectMany(States).Distinct()];

        IEnumerable<InputState> States(int language)
        {
            InputState[] modes = (language & 0x3FF) switch
            {
                0x04 => [InputState.Chinese, InputState.English],
                0x09 => [InputState.EnglishKeyboard],
                _ when HasModes(language) => [ForLanguage(language, InputState.Chinese), ForLanguage(language, InputState.English)],
                _ => [ForLanguage(language)],
            };
            var methods = choices?.Invoke(language) ?? [];
            if (methods.Count == 0 || modes[0] == InputState.EnglishKeyboard) return modes;
            return methods.SelectMany(m => modes.Select(mode => ForMethod(m.Id, mode.Mode())));
        }
    }

    /// <summary>How settings store a state, e.g. "Chinese", "Language:0407", "Language:0411:Native" or "Method:0804{…}{…}:Chinese".</summary>
    public static string Text(InputState state)
    {
        if (state.Method() is { } id)
            return $"{MethodPrefix}{id.Language:X4}{id.Clsid:B}{id.Profile:B}{ModeText(id.Language, state.Mode())}";
        return state.Language() is { } language ? $"{LanguagePrefix}{language:X4}{ModeText(language, state.Mode())}" : state.ToString();
    }

    public static InputState? Parse(string? text)
    {
        if (text is null) return null;
        if (text.StartsWith(LanguagePrefix, StringComparison.OrdinalIgnoreCase))
        {
            string rest = text[LanguagePrefix.Length..];
            int end = rest.IndexOf(':') is >= 0 and var colon ? colon : rest.Length;
            return Hex(rest[..end]) is { } language && ParseMode(language, rest[end..]) is { } mode ? ForLanguage(language, mode) : null;
        }
        if (text.StartsWith(MethodPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string rest = text[MethodPrefix.Length..];
            if (rest.Length < 80 || Hex(rest[..4]) is not { } language || !Guid.TryParseExact(rest[4..42], "B", out var clsid) || !Guid.TryParseExact(rest[42..80], "B", out var profile)) return null;
            return ParseMode(language, rest[80..]) is { } mode ? ForMethod(new MethodId(language, clsid, profile), mode) : null;
        }
        return Enum.GetValues<InputState>().Cast<InputState?>().FirstOrDefault(s => s.ToString()!.Equals(text, StringComparison.OrdinalIgnoreCase));
    }

    private static string ModeText(int language, InputState mode) => mode switch
    {
        InputState.Unknown => "",
        InputState.English => ":English",
        _ => (language & 0x3FF) == 0x04 ? ":Chinese" : ":Native",
    };

    private static InputState? ParseMode(int language, string text) =>
        text == "" ? InputState.Unknown : !HasModes(language) ? null
        : new InputState?[] { InputState.Chinese, InputState.English }.FirstOrDefault(m => ModeText(language, m!.Value) == text);

    private static int? Hex(string text) =>
        int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value) && value is > 0 and <= 0xFFFF ? value : null;
}

public sealed class InputStateConverter : JsonConverter<InputState>
{
    public override InputState Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        InputStates.Parse(reader.TokenType == JsonTokenType.String ? reader.GetString() : null) ?? throw new JsonException("Unknown input state.");

    public override void Write(Utf8JsonWriter writer, InputState value, JsonSerializerOptions options) => writer.WriteStringValue(InputStates.Text(value));
}

/// <summary>A shortcut action is a name of its own or the state to switch to.</summary>
public sealed class ShortcutActionConverter : JsonConverter<ShortcutAction>
{
    public override ShortcutAction Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        string? text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        foreach (var action in Enum.GetValues<ShortcutAction>())
            if (action.ToString().Equals(text, StringComparison.OrdinalIgnoreCase)) return action;
        return InputStates.Parse(text) is { } state and not InputState.Unknown ? (ShortcutAction)(int)state : throw new JsonException("Unknown shortcut action.");
    }

    public override void Write(Utf8JsonWriter writer, ShortcutAction value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Enum.IsDefined(value) ? value.ToString() : InputStates.Text((InputState)(int)value));
}
