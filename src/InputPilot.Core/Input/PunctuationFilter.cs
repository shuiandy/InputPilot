using System.Runtime.InteropServices;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;

namespace InputPilot.Core.Input;

/// <summary>
/// Types English punctuation while the Chinese IME stays on. The keyboard hook exists only while a program
/// that asked for it is in front and in Chinese state. Keys are never logged; the only ones held back are
/// those pressed in the few milliseconds the IME needs to commit pinyin, so that the order stays right.
/// </summary>
public sealed class PunctuationFilter : IDisposable
{
    private const nint Own = KeyboardHook.Own;
    private const nint Replayed = 0x49505052; // marks keys that were held back and now take their turn
    private const int CommitMs = 25, CommitTimeoutMs = 300, CommitAttempts = 3, HoldLimitMs = 2000;
    private const ushort Space = 0x20, F24 = 0x87;
    private const string WeChatCandidates = "WeType.NativeCandidate.Direct2D.v2", WindowsCandidates = "ApplicationFrameWindow";
    private const int UnseenMs = 40;     // measured: without it a third of the bursts came out in the wrong order
    private const int SettleMs = 30;     // Microsoft Pinyin hides its window up to 25 ms before the text arrives
    private const uint InputBand = 3;    // the layer Windows shows candidates, emoji panel and touch keyboard in

    private readonly PunctuationTracker _tracker = new();
    private readonly HashSet<uint> _swallowed = [];
    private readonly Action<Exception>? _onError;
    private readonly List<KeyboardHook.INPUT> _held = [];
    private int _heldReplayed; // the first entries of _held: older keys, held back a second time
    private int _replaying;    // replayed keys that have not come through the hook yet
    private long _holdingSince;
    private (char Character, bool Shift)? _waiting; // typed once the pinyin before it has been committed
    private MessageThread? _thread;
    private KeyboardHook? _hook;
    private volatile nint _window;

    public PunctuationFilter(Action<Exception>? onError = null) => _onError = onError;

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
        else if (_hook is null)
        {
            _hook = new KeyboardHook(Handle, _onError);
        }
    }

    private void Unhook()
    {
        if (_waiting is { } waiting) Finish(waiting); else Release();
        _hook?.Dispose();
        _hook = null;
        // Nothing passes the hook any more, so whatever is still held goes out as it is.
        if (_held.Count > 0) Send(_held);
        _held.Clear();
        _swallowed.Clear();
        (_waiting, _heldReplayed, _replaying) = (null, 0, 0);
    }

    private bool Holding => _waiting is not null || _replaying > 0 || _held.Count > 0;

    /// <summary>Returns true to swallow the key.</summary>
    private bool Handle(bool down, in KeyboardHook.Key key)
    {
        if (key.Extra is Own or KeyboardHook.Mask) return false;
        uint vk = key.Vk;
        bool replayed = key.Extra == Replayed;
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
            var input = Key((ushort)vk, (ushort)key.Scan, (key.Flags & 1) | (down ? 0u : 2u), Replayed);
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
            bool shown = CandidatesVisible();
            if (!Send(CommitKeys())) return false;
            _waiting = (character, shift);
            _holdingSince = Environment.TickCount64;
            _ = Task.Run(() => WaitForCommit((character, shift), shown));
        }
        else if (!Send(Character(character, shift))) return false;
        _swallowed.Add(vk);
        return true;
    }

    /// <summary>The IME commits asynchronously; a character sent right behind the space can land in front of the text.</summary>
    private void WaitForCommit((char Character, bool Shift) waiting, bool shown)
    {
        // Typed so fast that the window has not appeared yet: that it is not there says nothing for a while.
        if (!shown) Thread.Sleep(UnseenMs);
        for (int attempt = 1; ; attempt++)
        {
            long start = Environment.TickCount64;
            do Thread.Sleep(CommitMs); while (CandidatesVisible() && Environment.TickCount64 - start < CommitTimeoutMs);
            if (!CandidatesVisible() || attempt == CommitAttempts) break;
            Send(CommitKeys()); // the first candidate covered only part of the pinyin
        }
        if (ChineseIme.Recent != ImeKind.WeChat) Thread.Sleep(SettleMs);
        _thread?.Post(() => Finish(waiting));
    }

    /// <summary>Microsoft Pinyin takes Shift+Space for its full-width shortcut, so let go of Shift for a moment.</summary>
    private static List<KeyboardHook.INPUT> CommitKeys()
    {
        List<KeyboardHook.INPUT> space = [Key(Space, 0x39, 0), Key(Space, 0x39, 2)];
        if (!Down(0x10) || ChineseIme.Recent == ImeKind.WeChat) return space;
        var (vk, scan) = Down(0xA1) ? ((ushort)0xA1, (ushort)0x36) : ((ushort)0xA0, (ushort)0x2A);
        return [Key(F24, 0x76, 0), Key(F24, 0x76, 2), Key(vk, scan, 2), .. space, Key(vk, scan, 0)]; // F24: not a lone tap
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
        List<KeyboardHook.INPUT> inputs = [.. _held];
        _held.Clear();
        _heldReplayed = 0;
        _holdingSince = Environment.TickCount64;
        _replaying = inputs.Count; // set first: the hook runs while SendInput is still working
        if (!Send(inputs)) _replaying = 0;
    }

    private static bool Down(int vk) => GetAsyncKeyState(vk) < 0;

    private static bool CandidatesVisible()
    {
        if (ChineseIme.Recent == ImeKind.WeChat)
        {
            for (nint h = 0; (h = FindWindowExW(0, h, WeChatCandidates, null)) != 0;)
                if (Native.IsWindowVisible(h)) return true;
            return false;
        }
        for (nint h = 0; (h = FindWindowExW(0, h, WindowsCandidates, null)) != 0;)
            if (Native.IsWindowVisible(h) && GetWindowBand(h, out uint band) && band == InputBand
                && DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked == 0) return true;
        return false;
    }

    /// <summary>
    /// With Shift down an unused key goes first: the IME never sees the replaced key, and would otherwise take
    /// the release for a lone Shift tap and switch to English.
    /// </summary>
    private static List<KeyboardHook.INPUT> Character(char character, bool shift) =>
    [
        .. shift ? new[] { Key(F24, 0x76, 0), Key(F24, 0x76, 2) } : [],
        Key(0, character, 4), Key(0, character, 4 | 2),
    ];

    private static bool Send(List<KeyboardHook.INPUT> inputs) => KeyboardHook.Send(inputs);
    private static KeyboardHook.INPUT Key(ushort vk, ushort scan, uint flags, nint extra = Own) => KeyboardHook.Input(vk, scan, flags, extra);

    public void Dispose()
    {
        _window = 0;
        _thread?.Post(Unhook);
        _thread?.Dispose();
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern bool GetWindowBand(nint hwnd, out uint band);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string cls, string? title);
}
