namespace InputPilot.Core.Input;

/// <summary>A shortcut such as "Ctrl+Alt+1", stored in the settings file in that form.</summary>
public readonly record struct KeyCombo(bool Ctrl, bool Alt, bool Shift, int Key)
{
    private static readonly Dictionary<int, string> Names = CreateNames();

    private static Dictionary<int, string> CreateNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x20] = "Space", [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home",
            [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x2D] = "Insert",
            [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`",
            [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
        };
        for (int c = '0'; c <= '9'; c++) { names[c] = ((char)c).ToString(); names[0x60 + c - '0'] = "Num" + (char)c; }
        for (int c = 'A'; c <= 'Z'; c++) names[c] = ((char)c).ToString();
        for (int i = 1; i <= 24; i++) names[0x6F + i] = "F" + i;
        return names;
    }

    /// <summary>Two modifiers are required so a shortcut cannot take over everyday keys such as Ctrl+C.</summary>
    public bool IsValid => Names.ContainsKey(Key) && (Ctrl ? 1 : 0) + (Alt ? 1 : 0) + (Shift ? 1 : 0) >= 2;

    public override string ToString() =>
        (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + Names.GetValueOrDefault(Key, "?");

    public static KeyCombo? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        bool ctrl = false, alt = false, shift = false;
        foreach (string part in parts[..^1])
            switch (part.ToLowerInvariant())
            {
                case "ctrl": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                default: return null;
            }
        int key = Names.FirstOrDefault(n => n.Value.Equals(parts[^1], StringComparison.OrdinalIgnoreCase)).Key;
        var combo = new KeyCombo(ctrl, alt, shift, key);
        return combo.IsValid ? combo : null;
    }
}
