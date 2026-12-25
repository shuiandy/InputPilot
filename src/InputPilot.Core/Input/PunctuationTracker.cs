namespace InputPilot.Core.Input;

/// <param name="Character">What to type instead of the key; null leaves the key alone.</param>
/// <param name="CommitFirst">Pinyin is waiting in the IME and must be committed first, or it would be lost.</param>
public readonly record struct KeyDecision(char? Character, bool CommitFirst)
{
    public static readonly KeyDecision Pass = new(null, false);
}

/// <summary>
/// Decides which key presses to replace with an English character while a Chinese IME is active, and keeps
/// track of whether pinyin is being composed.
/// </summary>
public sealed class PunctuationTracker
{
    /// <summary>The candidate window follows the keyboard with a delay; within this time trust the keys instead.</summary>
    public const long WindowLagMs = 150;

    private const int Back = 0x08, Tab = 0x09, Shift = 0x10, Control = 0x11, Alt = 0x12, Caps = 0x14, PageUp = 0x21, Down = 0x28, Apostrophe = 0xDE;

    // Keys that Chinese IMEs turn into Chinese punctuation, by virtual key on the US layout they all use.
    private static readonly Dictionary<int, (char? Plain, char? Shifted)> Keys = new()
    {
        [0xBC] = (',', '<'), [0xBE] = ('.', '>'), [0xBF] = ('/', '?'), [0xBA] = (';', ':'), [Apostrophe] = ('\'', '"'),
        [0xDB] = ('[', '{'), [0xDD] = (']', '}'), [0xDC] = ('\\', '|'), [0xC0] = ('`', '~'), [0xBD] = (null, '_'),
        ['1'] = (null, '!'), ['4'] = (null, '$'), ['6'] = (null, '^'), ['9'] = (null, '('), ['0'] = (null, ')'),
    };

    private int _letters;
    private long _changedAt = long.MinValue / 2;
    private bool _navigated, _windowSeen, _typed;

    /// <summary>
    /// The input method uses its candidate window for messages too, e.g. for a second after Shift switched the mode.
    /// Then the window counts only once a letter was typed.
    /// </summary>
    public bool WindowShowsTips { get; set; }

    /// <summary>Such a message was up when the current pinyin was begun, so the window may outlast it.</summary>
    public bool StartedDuringTip { get; private set; }

    public void Reset() => (_letters, _navigated, _windowSeen, _typed, _changedAt) = (0, false, false, false, long.MinValue / 2);

    /// <param name="candidates">Whether the IME's candidate window is visible.</param>
    public KeyDecision KeyDown(int vk, bool shift, bool otherModifier, bool capsLock, bool candidates, long now)
    {
        if (vk is >= Shift and <= Alt or Caps or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C) return KeyDecision.Pass;
        if (!candidates && now - _changedAt >= WindowLagMs) _typed = false;
        bool tip = candidates && WindowShowsTips && !_typed;
        if (tip) candidates = false;
        _windowSeen |= candidates;
        if (otherModifier) return KeyDecision.Pass;

        bool composing = Composing(candidates, now);
        if (!composing) _navigated = false;

        if (vk is >= 'A' and <= 'Z')
        {
            if (!_typed) StartedDuringTip = tip;
            _typed = true;
            // Capitals on their own go straight into the text; inside pinyin they join it.
            if (composing || (!shift && !capsLock)) { _letters++; _changedAt = now; }
            return KeyDecision.Pass;
        }
        if (vk == Back)
        {
            if (_letters > 0) { _letters--; _changedAt = now; }
            return KeyDecision.Pass;
        }
        // The user may have highlighted a candidate that covers only part of the pinyin.
        if (composing && vk is Tab or (>= PageUp and <= Down)) { _navigated = true; return KeyDecision.Pass; }

        if (Keys.TryGetValue(vk, out var pair) && (shift ? pair.Shifted : pair.Plain) is { } character)
        {
            if (composing && vk == Apostrophe && !shift) return KeyDecision.Pass; // separates syllables: xi'an
            // Space would then commit only that part and the rest would be lost, so let the IME finish by itself.
            bool leave = composing && _navigated;
            Ended(now);
            return leave ? KeyDecision.Pass : new KeyDecision(character, composing);
        }
        if (composing && !shift && vk is 0xBD or 0xBB) { _navigated = true; return KeyDecision.Pass; } // - and = turn pages
        Ended(now);
        return KeyDecision.Pass;
    }

    private bool Composing(bool candidates, long now)
    {
        if (now - _changedAt < WindowLagMs || !_windowSeen) return _letters > 0;
        return candidates;
    }

    private void Ended(long now) => (_letters, _navigated, _changedAt) = (0, false, now);
}
