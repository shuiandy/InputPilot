using System.Runtime.InteropServices;
using InputPilot.Core.Config;

namespace InputPilot.Core.Input;

/// <summary>
/// Listens for the configured shortcuts and follows changes to the settings. Key combinations are registered
/// with Windows; lone modifier taps need a keyboard hook, which exists only while such a shortcut is set.
/// </summary>
public sealed class HotkeyListener : IDisposable
{
    private const uint WmHotkey = 0x0312;

    private readonly ConfigStore _config;
    private readonly MessageThread _thread;
    private readonly Action<Exception>? _onError;
    private readonly List<ShortcutAction> _registered = []; // a hotkey's id is its index here
    private readonly Dictionary<ModifierTap, ShortcutAction> _taps = [];
    private readonly ModifierTapDetector _detector = new();
    private readonly KeyboardHook.Handler _onKey;
    private KeyboardHook? _hook;
    private volatile bool _suspended;
    private volatile IReadOnlySet<ShortcutAction> _unavailable = new HashSet<ShortcutAction>();

    public HotkeyListener(ConfigStore config, Action<Exception>? onError = null)
    {
        (_config, _onError, _onKey) = (config, onError, OnKey);
        _thread = new MessageThread("InputPilot.Hotkeys", OnMessage, onError, () => { _hook?.Dispose(); _hook = null; });
        _config.Changed += Refresh;
        Refresh();
    }

    /// <summary>Raised on the hotkey thread with the time the keys first went down.</summary>
    public event Action<ShortcutAction, long, InputTarget>? Pressed;
    public event Action? Registered;

    /// <summary>Raised instead of <see cref="Pressed"/> while suspended, on the hotkey thread.</summary>
    public event Action<ModifierTap>? Tapped;

    /// <summary>Shortcuts another program already owns.</summary>
    public IReadOnlySet<ShortcutAction> Unavailable => _unavailable;

    /// <summary>Set while the user is choosing a shortcut, so that pressing an existing one does not trigger it.</summary>
    public bool Suspended { get => _suspended; set { _suspended = value; Refresh(); } }

    private void OnMessage(uint message, nint id)
    {
        if (message == WmHotkey && id >= 0 && id < _registered.Count)
            Pressed?.Invoke(_registered[(int)id], Environment.TickCount64, InputTarget.Current);
    }

    private bool OnKey(bool down, in KeyboardHook.Key key)
    {
        if (key.Extra is KeyboardHook.Mask or KeyboardHook.Own) return false;
        if (down && ModifierTap.FromKey((int)key.Vk) != 0 && Held() == 0) MouseUsed(); // forget earlier clicks
        if (_detector.Key((int)key.Vk, down, Held(), !down && MouseUsed(), Environment.TickCount64) is not { } tap) return false;
        if (_suspended)
        {
            if (!tap.Tap.Twice) KeyboardHook.SendMask();
            _thread.Post(() => Tapped?.Invoke(tap.Tap));
            return false;
        }
        bool twice = tap.Tap.Twice && _taps.ContainsKey(tap.Tap);
        if (!_taps.TryGetValue(tap.Tap with { Twice = twice }, out var action)) return false;
        // A lone release would open a menu (Alt) or switch the IME (Shift), so press another key first. The second
        // of two taps must get through instead: it undoes what the first one did.
        var target = InputTarget.Current;
        long since = twice ? tap.Since : Environment.TickCount64;
        if (!twice) KeyboardHook.SendMask();
        _thread.Post(() => Pressed?.Invoke(action, since, target));
        return false;
    }

    internal static Modifiers Held()
    {
        var held = Modifiers.None;
        for (int vk = 0xA0; vk <= 0xA5; vk++) if (GetAsyncKeyState(vk) < 0) held |= ModifierTap.FromKey(vk);
        if (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0) held |= (Modifiers)64; // Windows key: never a lone tap
        return held;
    }

    /// <summary>Down now or pressed since the last call.</summary>
    internal static bool MouseUsed()
    {
        bool used = false;
        foreach (int button in (ReadOnlySpan<int>)[1, 2, 4]) used |= GetAsyncKeyState(button) != 0;
        return used;
    }

    private void Refresh() => _thread.Post(() =>
    {
        for (int id = 0; id < _registered.Count; id++) UnregisterHotKey(0, id);
        _registered.Clear();
        _taps.Clear();
        _detector.Reset();
        if (!_suspended)
        {
            var unavailable = new HashSet<ShortcutAction>();
            foreach (var shortcut in _config.Current.Shortcuts)
            {
                if (ModifierTap.Parse(shortcut.Keys) is { } tap) { _taps[tap] = shortcut.Action; continue; }
                if (KeyCombo.Parse(shortcut.Keys) is not { } combo) continue;
                uint modifiers = (combo.Alt ? 1u : 0) | (combo.Ctrl ? 2u : 0) | (combo.Shift ? 4u : 0) | 0x4000; // no repeat
                if (RegisterHotKey(0, _registered.Count, modifiers, (uint)combo.Key)) _registered.Add(shortcut.Action);
                else unavailable.Add(shortcut.Action);
            }
            _unavailable = unavailable;
        }
        if (_taps.Count == 0 && !_suspended) { _hook?.Dispose(); _hook = null; }
        else _hook ??= new KeyboardHook(_onKey, _onError);
        if (!_suspended) Registered?.Invoke();
    });

    public void Dispose()
    {
        _config.Changed -= Refresh;
        _thread.Post(() => { _hook?.Dispose(); _hook = null; });
        _thread.Dispose(); // Windows drops a thread's hotkeys when it ends
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
}
