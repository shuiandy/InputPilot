namespace InputPilot.Core.Input;

[Flags]
public enum Modifiers { None = 0, LCtrl = 1, RCtrl = 2, LShift = 4, RShift = 8, LAlt = 16, RAlt = 32 }

/// <summary>Modifier keys pressed and released on their own, once or twice: "RCtrl", "LShift x2".</summary>
public readonly record struct ModifierTap(Modifiers Keys, bool Twice)
{
    private const string TwiceSuffix = " x2";

    public override string ToString()
    {
        var keys = Keys; // a lambda in a struct cannot use its members
        return string.Join('+', Enum.GetValues<Modifiers>().Where(m => m != 0 && keys.HasFlag(m))) + (Twice ? TwiceSuffix : "");
    }

    public static ModifierTap? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        bool twice = text.EndsWith(TwiceSuffix, StringComparison.OrdinalIgnoreCase);
        if (twice) text = text[..^TwiceSuffix.Length];
        var keys = Modifiers.None;
        foreach (string part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (!char.IsLetter(part.FirstOrDefault()) || !Enum.TryParse(part, true, out Modifiers key) || !Enum.IsDefined(key) || key == 0) return null;
            keys |= key;
        }
        return new ModifierTap(keys, twice);
    }

    public static Modifiers FromKey(int vk) => vk switch
    {
        0xA0 or 0x10 => Modifiers.LShift, 0xA1 => Modifiers.RShift,
        0xA2 or 0x11 => Modifiers.LCtrl, 0xA3 => Modifiers.RCtrl,
        0xA4 or 0x12 => Modifiers.LAlt, 0xA5 => Modifiers.RAlt,
        _ => Modifiers.None,
    };

    /// <summary>One tap and two taps of the same keys cannot both be used: the first tap would already act.</summary>
    public static bool Conflict(string a, string b) =>
        a.Equals(b, StringComparison.OrdinalIgnoreCase) || (Parse(a) is { } x && Parse(b) is { } y && x.Keys == y.Keys);
}

/// <param name="Since">When the first key of the tap (or pair of taps) went down.</param>
public readonly record struct TapEvent(ModifierTap Tap, long Since);

/// <summary>Recognizes lone modifier taps in the stream of key events.</summary>
public sealed class ModifierTapDetector
{
    public const long TapMs = 350, PairMs = 400;

    private Modifiers _keys, _lastKeys;
    private bool _spoiled = true;
    private long _start, _lastStart, _lastEnd;

    public void Reset() => (_keys, _lastKeys, _spoiled, _start, _lastStart, _lastEnd) = (0, 0, true, 0, 0, 0);

    /// <param name="held">Modifiers that are down according to Windows, not counting this event.</param>
    /// <param name="mouse">Whether a mouse button was used since the first key went down.</param>
    public TapEvent? Key(int vk, bool down, Modifiers held, bool mouse, long now)
    {
        var key = ModifierTap.FromKey(vk);
        if (key == 0)
        {
            if (down) { _spoiled = true; _lastKeys = 0; }
            return null;
        }
        var others = held & ~key;
        if (down)
        {
            if (held.HasFlag(key)) return null; // auto-repeat
            if (others == 0) (_keys, _spoiled, _start) = (0, false, now);
            _keys |= key;
            return null;
        }
        if (others != 0) return null; // wait for the last one
        bool valid = !_spoiled && !mouse && _keys != 0 && now - _start <= TapMs;
        _spoiled = true;
        if (!valid) { _lastKeys = 0; return null; }
        bool twice = _lastKeys == _keys && _start - _lastEnd <= PairMs;
        long since = twice ? _lastStart : _start;
        (_lastKeys, _lastStart, _lastEnd) = twice ? (0, 0, 0) : (_keys, _start, now);
        return new TapEvent(new ModifierTap(_keys, twice), since);
    }
}
