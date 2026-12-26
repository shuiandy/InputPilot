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
    private const string WeChatCandidates = "WeType.NativeCandidate.Direct2D.v2", SogouCandidates = "SoPY_Comp",
        WeaselCandidates = "WeaselPanel", BaiduCandidates = "BAIDU_CLASS_IME_87C946A9-47CC-4068-A02B-9381C1F11B24", WindowsCandidates = "ApplicationFrameWindow";
    private const int UnseenMs = 40;     // measured: without it a third of the bursts came out in the wrong order
    private const int SettleMs = 30;     // Microsoft Pinyin hides its window up to 25 ms before the text arrives
    // Measured in Edge when a letter follows right behind the character: with Weasel the character disappears
    // 19 times in 20 and with Baidu 2 times, with Microsoft Pinyin the letter does 17 times.
    private const int GapMs = 60;
    private const int ShiftLagMs = 50;
    private const uint InputBand = 3;    // the layer Windows shows candidates, emoji panel and touch keyboard in

    private readonly PunctuationTracker _tracker = new();
    private readonly HashSet<uint> _swallowed = [];
    private readonly Action<Exception>? _onError;
    private readonly List<KeyboardHook.INPUT> _held = [];
    private int _heldReplayed; // the first entries of _held: older keys, held back a second time
    private int _replaying;    // replayed keys that have not come through the hook yet
    private long _holdingSince;
    // Reference identity distinguishes A -> B -> A and consecutive commits of the same punctuation.
    private sealed record Session(InputTarget Target, ImeKind Kind);
    private sealed record Commit(Session Owner, char Character, bool Shift);
    private Commit? _waiting;
    private Commit? _pause;    // its character is out, the next key has to wait a moment
    private Session? _active;  // published by the engine, invalidated immediately on focus loss
    private Session? _session; // owns the queue, accessed only on the hook thread
    private (ushort Vk, bool Down, long At) _lastShift = (0, false, long.MinValue / 2);
    private MessageThread? _thread;
    private KeyboardHook? _hook;

    public PunctuationFilter(Action<Exception>? onError = null) => _onError = onError;

    /// <summary>Only the engine queries input methods. The hook never waits for COM.</summary>
    public void SetTarget(InputTarget target, ImeKind kind)
    {
        if (Volatile.Read(ref _active) is { } current && current.Target == target && current.Kind == kind) return;
        _thread ??= new MessageThread("InputPilot.Punctuation", onError: _onError, onExit: () => { Discard(); _hook?.Dispose(); _hook = null; });
        if (!target.IsCurrent) return;
        Volatile.Write(ref _active, new Session(target, kind));
        _thread.Post(Update);
    }

    public void CheckFocus()
    {
        if (Volatile.Read(ref _active) is { } owner && !owner.Target.IsCurrent) Cancel(owner);
    }

    public void Cancel()
    {
        if (Interlocked.Exchange(ref _active, null) is not null) _thread?.Post(Update);
    }

    private void Cancel(Session owner)
    {
        if (ReferenceEquals(Interlocked.CompareExchange(ref _active, null, owner), owner)) _thread?.Post(Update);
    }

    private bool Current(Session owner) => ReferenceEquals(Volatile.Read(ref _active), owner) && owner.Target.IsCurrent;

    private void Update()
    {
        var next = Volatile.Read(ref _active);
        if (!ReferenceEquals(next, _session)) { Discard(); _session = next; }
        if (next is null) { _hook?.Dispose(); _hook = null; }
        else _hook ??= new KeyboardHook(Handle, _onError);
    }

    private void Discard()
    {
        // Never flush text on focus loss. A previously delivered Shift-down still needs its up.
        var releases = ModifierReleases(_held);
        _held.Clear();
        _swallowed.Clear();
        (_waiting, _heldReplayed, _replaying, _pause) = (null, 0, 0, null);
        _tracker.Reset();
        if (releases.Count > 0) Send(releases);
    }

    internal static List<KeyboardHook.INPUT> ModifierReleases(List<KeyboardHook.INPUT> held)
    {
        List<KeyboardHook.INPUT> releases = [];
        HashSet<ushort> pressed = [];
        foreach (var input in held)
        {
            var key = input.key;
            if (ModifierTap.FromKey(key.vk) == 0 && key.vk is not (0x5B or 0x5C)) continue;
            if ((key.flags & 2) == 0) pressed.Add(key.vk);
            else if (!pressed.Remove(key.vk)) releases.Add(Key(key.vk, key.scan, key.flags));
        }
        return releases;
    }

    private bool Holding => _waiting is not null || _replaying > 0 || _held.Count > 0 || _pause is not null;

    private bool Handle(bool down, in KeyboardHook.Key key)
    {
        bool swallow = Process(down, key);
        if (!swallow && key.Vk is (0x10 or 0xA0 or 0xA1)) _lastShift = ((ushort)key.Vk, down, Environment.TickCount64);
        return swallow;
    }

    /// <summary>
    /// Windows may hand the next key to the hook before it has recorded the Shift just let through, so right after
    /// one its own word counts. Zero when neither Shift key is down.
    /// </summary>
    private ushort ShiftDown() => Environment.TickCount64 - _lastShift.At < ShiftLagMs
        ? _lastShift.Down ? _lastShift.Vk : (ushort)0
        : Down(0xA1) ? (ushort)0xA1 : Down(0x10) ? (ushort)0xA0 : (ushort)0;

    /// <summary>Returns true to swallow the key.</summary>
    private bool Process(bool down, in KeyboardHook.Key key)
    {
        if (key.Extra is Own or KeyboardHook.Mask) return false;
        uint vk = key.Vk;
        bool replayed = key.Extra == Replayed;
        if (_session is not { } owner || !Current(owner))
        {
            if (_session is { } stale) Cancel(stale);
            return replayed;
        }
        if (replayed && _replaying == 0) return true;
        if (replayed && _replaying > 0 && --_replaying == 0) _thread!.Post(Release); // for keys held meanwhile
        else if (Holding && Environment.TickCount64 - _holdingSince > HoldLimitMs)
        {
            // Never leave the keyboard stuck, whatever went wrong.
            _waiting = null;
            _replaying = 0;
            _pause = null;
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

        bool shift = ShiftDown() != 0;
        bool shown = CandidatesVisible(owner.Kind);
        _tracker.WindowShowsTips = owner.Kind == ImeKind.Weasel;
        var decision = _tracker.KeyDown((int)vk, shift, Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C),
            (GetKeyState(0x14) & 1) != 0, shown, Environment.TickCount64);
        if (decision.Character is not { } character) return false;
        if (decision.CommitFirst)
        {
            if (!Current(owner) || !Send(CommitKeys(owner.Kind))) return false;
            var pending = _waiting = new Commit(owner, character, shift);
            _holdingSince = Environment.TickCount64;
            int attempts = _tracker.StartedDuringTip ? 1 : CommitAttempts;
            _ = Task.Run(() => WaitForCommit(pending, shown, attempts));
        }
        else if (!Current(owner) || !Send(Character(character, shift))) return false;
        _swallowed.Add(vk);
        return true;
    }

    /// <summary>The IME commits asynchronously; a character sent right behind the space can land in front of the text.</summary>
    private void WaitForCommit(Commit waiting, bool shown, int attempts)
    {
        try
        {
            // Typed so fast that the window has not appeared yet: that it is not there says nothing for a while.
            if (!shown) Thread.Sleep(UnseenMs);
            for (int attempt = 1; ; attempt++)
            {
                long start = Environment.TickCount64;
                do
                {
                    Thread.Sleep(CommitMs);
                    if (!Current(waiting.Owner)) { Cancel(waiting.Owner); return; }
                } while (CandidatesVisible(waiting.Owner.Kind) && Environment.TickCount64 - start < CommitTimeoutMs);
                if (!CandidatesVisible(waiting.Owner.Kind) || attempt == attempts) break;
                _thread?.Post(() =>
                {
                    if (ReferenceEquals(_waiting, waiting) && Current(waiting.Owner)) Send(CommitKeys(waiting.Owner.Kind));
                });
            }
            if (waiting.Owner.Kind != ImeKind.WeChat) Thread.Sleep(SettleMs);
            _thread?.Post(() => Finish(waiting));
        }
        catch (Exception e)
        {
            _onError?.Invoke(e);
            _thread?.Post(() =>
            {
                if (ReferenceEquals(_waiting, waiting)) { _waiting = null; Release(); }
            });
        }
    }

    /// <summary>Microsoft Pinyin takes Shift+Space for its full-width shortcut, so let go of Shift for a moment.</summary>
    private List<KeyboardHook.INPUT> CommitKeys(ImeKind kind)
    {
        List<KeyboardHook.INPUT> space = [Key(Space, 0x39, 0), Key(Space, 0x39, 2)];
        ushort vk = ShiftDown();
        if (vk == 0 || kind == ImeKind.WeChat) return space;
        ushort scan = vk == 0xA1 ? (ushort)0x36 : (ushort)0x2A;
        return [Key(F24, 0x76, 0), Key(F24, 0x76, 2), Key(vk, scan, 2), .. space, Key(vk, scan, 0)]; // F24: not a lone tap
    }

    private void Finish(Commit waiting)
    {
        if (!ReferenceEquals(_waiting, waiting)) return;
        if (!Current(waiting.Owner)) { Cancel(waiting.Owner); return; }
        bool gap = waiting.Owner.Kind is ImeKind.Weasel or ImeKind.Baidu or ImeKind.MicrosoftPinyin;
        if (gap) _pause = waiting; // set first: the hook runs while SendInput is still working
        _waiting = null;
        Send(Character(waiting.Character, waiting.Shift));
        if (!gap) { Release(); return; }
        _ = Task.Delay(GapMs).ContinueWith(_ =>
        {
            try
            {
                _thread?.Post(() =>
                {
                    if (!ReferenceEquals(_pause, waiting)) return;
                    _pause = null;
                    Release();
                });
            }
            catch (Exception e)
            {
                _onError?.Invoke(e);
                _thread?.Post(() =>
                {
                    if (ReferenceEquals(_pause, waiting)) { _pause = null; Release(); }
                });
            }
        });
    }

    /// <summary>
    /// Lets the held keys through. They pass the hook again and may need replacing themselves; anything newer
    /// stays behind them until the last one has passed.
    /// </summary>
    private void Release()
    {
        if (_waiting is not null || _replaying > 0 || _pause is not null || _held.Count == 0) return;
        if (_session is not { } owner || !Current(owner)) { Discard(); return; }
        List<KeyboardHook.INPUT> inputs = [.. _held];
        _held.Clear();
        _heldReplayed = 0;
        _holdingSince = Environment.TickCount64;
        _replaying = inputs.Count; // set first: the hook runs while SendInput is still working
        int sent = KeyboardHook.SendCount(inputs);
        if (sent < inputs.Count)
        {
            _replaying = Math.Max(0, _replaying - (inputs.Count - sent));
            if (_replaying == 0 && _held.Count > 0) _thread!.Post(Release);
        }
    }

    private static bool Down(int vk) => GetAsyncKeyState(vk) < 0;

    private static bool CandidatesVisible(ImeKind kind)
    {
        // Doubao's status bar has the same class as its candidates and nothing else to tell them apart, so there it
        // depends on the keys alone.
        if (kind == ImeKind.Doubao) return false;
        string? own = kind switch
        {
            ImeKind.WeChat => WeChatCandidates, ImeKind.Sogou => SogouCandidates, ImeKind.Weasel => WeaselCandidates,
            ImeKind.Baidu => BaiduCandidates, _ => null,
        };
        if (own is not null)
        {
            string? title = kind == ImeKind.Baidu ? "inputBar" : null; // its status bar has the same class
            for (nint h = 0; (h = FindWindowExW(0, h, own, title)) != 0;)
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
        Cancel();
        _thread?.Dispose();
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern bool GetWindowBand(nint hwnd, out uint band);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string cls, string? title);
}
