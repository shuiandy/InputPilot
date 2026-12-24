using System.Runtime.InteropServices;
using InputPilot.Core.Config;

namespace InputPilot.Core.Input;

/// <summary>Registers the configured shortcuts with Windows and follows changes to the settings.</summary>
public sealed class HotkeyListener : IDisposable
{
    private const uint WmHotkey = 0x0312;

    private readonly ConfigStore _config;
    private readonly MessageThread _thread;
    private readonly List<int> _registered = [];
    private volatile bool _suspended;
    private volatile IReadOnlySet<ShortcutAction> _unavailable = new HashSet<ShortcutAction>();

    public HotkeyListener(ConfigStore config, Action<Exception>? onError = null)
    {
        _config = config;
        _thread = new MessageThread("InputPilot.Hotkeys",
            (message, id) => { if (message == WmHotkey) Pressed?.Invoke((ShortcutAction)(int)id); }, onError);
        _config.Changed += Refresh;
        Refresh();
    }

    /// <summary>Raised on the hotkey thread.</summary>
    public event Action<ShortcutAction>? Pressed;
    public event Action? Registered;

    /// <summary>Shortcuts another program already owns.</summary>
    public IReadOnlySet<ShortcutAction> Unavailable => _unavailable;

    /// <summary>Set while the user is choosing a shortcut, so that pressing an existing one does not trigger it.</summary>
    public bool Suspended { get => _suspended; set { _suspended = value; Refresh(); } }

    private void Refresh() => _thread.Post(() =>
    {
        foreach (int id in _registered) UnregisterHotKey(0, id);
        _registered.Clear();
        if (_suspended) return;
        var unavailable = new HashSet<ShortcutAction>();
        foreach (var shortcut in _config.Current.Shortcuts)
        {
            if (KeyCombo.Parse(shortcut.Keys) is not { } combo) continue;
            uint modifiers = (combo.Alt ? 1u : 0) | (combo.Ctrl ? 2u : 0) | (combo.Shift ? 4u : 0) | 0x4000; // no repeat
            if (RegisterHotKey(0, (int)shortcut.Action, modifiers, (uint)combo.Key)) _registered.Add((int)shortcut.Action);
            else unavailable.Add(shortcut.Action);
        }
        _unavailable = unavailable;
        Registered?.Invoke();
    });

    public void Dispose()
    {
        _config.Changed -= Refresh;
        _thread.Dispose(); // Windows drops a thread's hotkeys when it ends
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}
