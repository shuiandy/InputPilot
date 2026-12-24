using System.Runtime.InteropServices;
using InputPilot.Core.Interop;

namespace InputPilot.Core.Input;

/// <summary>
/// Types English punctuation while the Chinese IME stays on. The keyboard hook exists only while a program
/// that asked for it is in front and in Chinese state. Keys are never logged; the only ones held back are
/// those pressed in the few milliseconds the IME needs to commit pinyin, so that the order stays right.
/// </summary>
public sealed class PunctuationFilter : IDisposable
{
    private const nint Own = 0x49505054;      // marks characters we type, which the hook ignores
    private const nint Replayed = 0x49505052; // marks keys that were held back and now take their turn
    private const int CommitMs = 25, CommitTimeoutMs = 300, CommitAttempts = 3, HoldLimitMs = 2000;
    private const ushort Space = 0x20, F24 = 0x87;
    private const string WeChatCandidates = "WeType.NativeCandidate.Direct2D.v2";

    private readonly PunctuationTracker _tracker = new();
    private readonly HashSet<uint> _swallowed = [];
    private readonly HookProc _proc;
    private readonly Action<Exception>? _onError;
    private readonly List<INPUT> _held = [];
    private int _heldReplayed; // the first entries of _held: older keys, held back a second time
    private int _replaying;    // replayed keys that have not come through the hook yet
    private long _holdingSince;
    private (char Character, bool Shift)? _waiting; // typed once the pinyin before it has been committed
    private MessageThread? _thread;
    private nint _hook;
    private volatile nint _window;

    public PunctuationFilter(Action<Exception>? onError = null) => (_proc, _onError) = (OnKey, onError);

    /// <summary>The window to act in, or 0 for none. Cheap to call repeatedly.</summary>
    public void SetWindow(nint window)
    {
        if (window == _window) return;
        _window = window;
        if (window == 0 && _thread is null) return;
        _thread ??= new MessageThread("InputPilot.Punctuation", onError: _onError);
        _thread.Post(Update);
    }

    private void Update()
    {
        _tracker.Reset();
        if (_window == 0) Unhook();
        else if (_hook == 0)
        {
            _hook = SetWindowsHookExW(13, _proc, GetModuleHandleW(null), 0);
            if (_hook == 0) throw new System.ComponentModel.Win32Exception();
        }
    }

    private void Unhook()
    {
        if (_waiting is { } waiting) Finish(waiting); else Release();
        if (_hook != 0) UnhookWindowsHookEx(_hook);
        _hook = 0;
        // Nothing passes the hook any more, so whatever is still held goes out as it is.
        if (_held.Count > 0) Send(_held);
        _held.Clear();
        _swallowed.Clear();
        (_waiting, _heldReplayed, _replaying) = (null, 0, 0);
    }

    private nint OnKey(int code, nint message, ref KBDLLHOOKSTRUCT key)
    {
        if (code >= 0 && key.extra != Own)
        {
            try { if (Handle(message is 0x0100 or 0x0104, in key)) return 1; }
            catch (Exception e) { _onError?.Invoke(e); }
        }
        return CallNextHookEx(0, code, message, ref key);
    }

    private bool Holding => _waiting is not null || _replaying > 0 || _held.Count > 0;

    /// <summary>Returns true to swallow the key.</summary>
    private bool Handle(bool down, in KBDLLHOOKSTRUCT key)
    {
        uint vk = key.vk;
        bool replayed = key.extra == Replayed;
        if (replayed && _replaying > 0 && --_replaying == 0) _thread!.Post(Release); // for keys held meanwhile
        else if (Holding && Environment.TickCount64 - _holdingSince > HoldLimitMs)
        {
            // Never leave the keyboard stuck, whatever went wrong.
            _waiting = null;
            _replaying = 0;
            _thread!.Post(Release);
        }

        if (!down && _swallowed.Remove(vk)) return true;
        if (_waiting is not null || (Holding && !replayed))
        {
            var input = Key((ushort)vk, (ushort)key.scan, (key.flags & 1) | (down ? 0u : 2u), Replayed);
            if (replayed) _held.Insert(_heldReplayed++, input); else _held.Add(input);
            return true;
        }
        if (!down) return false;
        _swallowed.Remove(vk); // a press that gets through needs its release too
        if (Native.GetForegroundWindow() != _window) { _tracker.Reset(); return false; }

        bool shift = Down(0x10);
        var decision = _tracker.KeyDown((int)vk, shift, Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C),
            (GetKeyState(0x14) & 1) != 0, CandidatesVisible(), Environment.TickCount64);
        if (decision.Character is not { } character) return false;
        if (decision.CommitFirst)
        {
            if (!Send([Key(Space, 0x39, 0), Key(Space, 0x39, 2)])) return false;
            _waiting = (character, shift);
            _holdingSince = Environment.TickCount64;
            _ = Task.Run(() => WaitForCommit((character, shift)));
        }
        else if (!Send(Character(character, shift))) return false;
        _swallowed.Add(vk);
        return true;
    }

    /// <summary>The IME commits asynchronously; a character sent right behind the space can land in front of the text.</summary>
    private void WaitForCommit((char Character, bool Shift) waiting)
    {
        for (int attempt = 1; ; attempt++)
        {
            long start = Environment.TickCount64;
            do Thread.Sleep(CommitMs); while (CandidatesVisible() && Environment.TickCount64 - start < CommitTimeoutMs);
            if (!CandidatesVisible() || attempt == CommitAttempts) break;
            Send([Key(Space, 0x39, 0), Key(Space, 0x39, 2)]); // the first candidate covered only part of the pinyin
        }
        _thread?.Post(() => Finish(waiting));
    }

    private void Finish((char Character, bool Shift) waiting)
    {
        if (_waiting != waiting) return; // given up already
        _waiting = null;
        if (Native.GetForegroundWindow() == _window || _window == 0) Send(Character(waiting.Character, waiting.Shift));
        Release();
    }

    /// <summary>
    /// Lets the held keys through. They pass the hook again and may need replacing themselves; anything newer
    /// stays behind them until the last one has passed.
    /// </summary>
    private void Release()
    {
        if (_waiting is not null || _replaying > 0 || _held.Count == 0) return;
        List<INPUT> inputs = [.. _held];
        _held.Clear();
        _heldReplayed = 0;
        _holdingSince = Environment.TickCount64;
        _replaying = inputs.Count; // set first: the hook runs while SendInput is still working
        if (!Send(inputs)) _replaying = 0;
    }

    private static bool Down(int vk) => GetAsyncKeyState(vk) < 0;

    private static bool CandidatesVisible()
    {
        for (nint h = 0; (h = FindWindowExW(0, h, WeChatCandidates, null)) != 0;)
            if (Native.IsWindowVisible(h)) return true;
        return false;
    }

    /// <summary>
    /// With Shift down an unused key goes first: the IME never sees the replaced key, and would otherwise take
    /// the release for a lone Shift tap and switch to English.
    /// </summary>
    private static List<INPUT> Character(char character, bool shift) =>
    [
        .. shift ? new[] { Key(F24, 0x76, 0), Key(F24, 0x76, 2) } : [],
        Key(0, character, 4), Key(0, character, 4 | 2),
    ];

    private static bool Send(List<INPUT> inputs) => SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>()) > 0;

    private static INPUT Key(ushort vk, ushort scan, uint flags, nint extra = Own) =>
        new() { type = 1, key = new KEYBDINPUT { vk = vk, scan = scan, flags = flags, extra = extra } };

    public void Dispose()
    {
        _window = 0;
        _thread?.Post(Unhook);
        _thread?.Dispose();
    }

    private delegate nint HookProc(int code, nint message, ref KBDLLHOOKSTRUCT key);
    [StructLayout(LayoutKind.Sequential)] private struct KBDLLHOOKSTRUCT { public uint vk, scan, flags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public nint extra; private readonly long _unionPadding; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public KEYBDINPUT key; }
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, ref KBDLLHOOKSTRUCT key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string cls, string? title);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
}
