using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using InputPilot.Core.Config;

namespace InputPilot.Core.Ime;

/// <summary>
/// Besides the three named states there is one for each other installed keyboard (its language id with a marker
/// bit) and, where a language has several input methods, one for each method and mode. The latter are numbered in
/// the order they turn up, so a number means nothing outside this process; settings store <see cref="Text"/>.
/// </summary>
public static class InputStates
{
    private const int OtherLanguage = 0x10000, SpecificMethod = 0x20000;
    private const string LanguagePrefix = "Language:", MethodPrefix = "Method:";
    private static readonly Lock Gate = new();
    private static readonly List<MethodId> Known = [];

    public static InputState ForLanguage(int language) => (InputState)(OtherLanguage | language);

    /// <param name="mode">Chinese or English for a Chinese input method, else Unknown.</param>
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

    /// <summary>The state without the choice of input method.</summary>
    public static InputState General(this InputState state) =>
        state.Method() is not { } id ? state : ((int)state & 3) != 0 ? (InputState)((int)state & 3) : ForLanguage(id.Language);

    /// <summary>A wish for "Chinese" is met by any Chinese input method; one for a certain method only by that one.</summary>
    public static bool Meets(this InputState state, InputState wanted) => state == wanted || state.General() == wanted;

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
                _ => [ForLanguage(language)],
            };
            var methods = choices?.Invoke(language) ?? [];
            if (methods.Count == 0 || modes[0] == InputState.EnglishKeyboard) return modes;
            return methods.SelectMany(m => modes.Select(mode => ForMethod(m.Id, mode.Language() is null ? mode : InputState.Unknown)));
        }
    }

    /// <summary>How settings store a state, e.g. "Chinese", "Language:0411" or "Method:0804{…}{…}:Chinese".</summary>
    public static string Text(InputState state)
    {
        if (state.Method() is { } id)
            return $"{MethodPrefix}{id.Language:X4}{id.Clsid:B}{id.Profile:B}" + (((int)state & 3) != 0 ? ":" + state.General() : "");
        return state.Language() is { } language ? $"{LanguagePrefix}{language:X4}" : state.ToString();
    }

    public static InputState? Parse(string? text)
    {
        if (text is null) return null;
        if (text.StartsWith(LanguagePrefix, StringComparison.OrdinalIgnoreCase))
            return Hex(text[LanguagePrefix.Length..]) is { } language ? ForLanguage(language) : null;
        if (text.StartsWith(MethodPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string rest = text[MethodPrefix.Length..];
            if (rest.Length < 80 || Hex(rest[..4]) is not { } language || !Guid.TryParseExact(rest[4..42], "B", out var clsid) || !Guid.TryParseExact(rest[42..80], "B", out var profile)) return null;
            InputState? mode = rest[80..] switch { "" => InputState.Unknown, ":Chinese" => InputState.Chinese, ":English" => InputState.English, _ => null };
            return mode is { } m ? ForMethod(new MethodId(language, clsid, profile), m) : null;
        }
        return Enum.GetValues<InputState>().Cast<InputState?>().FirstOrDefault(s => s.ToString()!.Equals(text, StringComparison.OrdinalIgnoreCase));
    }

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
