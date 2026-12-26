namespace InputPilot.Core.Input;

/// <summary>
/// Reports a lone Shift tap in one window. Doubao ignores its own Shift key while its open status is off, which is
/// how English is set there, so somebody else has to notice. The keyboard hook exists only during that time.
/// </summary>
public sealed class ShiftWatcher(Action<InputTarget> tapped, Action<Exception>? onError = null) : IDisposable
{
    private const int AfterReleaseMs = 60; // the window gets the release first, or Doubao would count it as a tap of its own

    private readonly ModifierTapDetector _detector = new();
    private object? _target; // a boxed InputTarget, so that it can be exchanged in one step
    private MessageThread? _thread;
    private KeyboardHook? _hook;

    /// <summary>Null stops watching.</summary>
    public void Watch(InputTarget? target)
    {
        if (Volatile.Read(ref _target) is InputTarget current ? current == target : target is null) return;
        Volatile.Write(ref _target, target);
        _thread ??= new MessageThread("InputPilot.Shift", onError: onError, onExit: () => { _hook?.Dispose(); _hook = null; });
        _thread.Post(() =>
        {
            if (Volatile.Read(ref _target) is null) { _hook?.Dispose(); _hook = null; }
            else _hook ??= new KeyboardHook(OnKey, onError);
        });
    }

    private bool OnKey(bool down, in KeyboardHook.Key key)
    {
        if (key.Extra is KeyboardHook.Mask or KeyboardHook.Own) return false;
        if (down && ModifierTap.FromKey((int)key.Vk) != 0 && HotkeyListener.Held() == 0) HotkeyListener.MouseUsed(); // forget earlier clicks
        if (_detector.Key((int)key.Vk, down, HotkeyListener.Held(), !down && HotkeyListener.MouseUsed(), Environment.TickCount64) is not { } tap
            || tap.Tap.Keys is not (Modifiers.LShift or Modifiers.RShift)) return false;
        if (Volatile.Read(ref _target) is InputTarget target)
            _ = Task.Delay(AfterReleaseMs).ContinueWith(_ => { if (Volatile.Read(ref _target) is InputTarget now && now == target) tapped(target); });
        return false;
    }

    public void Dispose()
    {
        Watch(null);
        _thread?.Dispose();
    }
}
