using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Interop;
using InputPilot.Core.Input;

namespace InputPilot.Core.Ime;

public enum InputState { Unknown, Chinese, English, EnglishKeyboard }

/// <summary>Raw IME values. A null means the window did not answer, e.g. because it runs elevated.</summary>
/// <param name="Method">The input method in use, set only when its language has several.</param>
public readonly record struct ImeSnapshot(nint Layout, bool? Open, int? Conversion, ImeKind Kind = ImeKind.Other, MethodId? Method = null,
    MethodId? SoleMethod = null)
{
    public int Language => (int)(Layout & 0xFFFF);
    public bool IsChineseLayout => (Language & 0x3FF) == 0x04;

    public InputState State => (Method, Mode) is ({ } method, not InputState.Unknown and var mode) && method.Language == Language
        ? InputStates.ForMethod(method, mode.Mode()) : Mode;

    // Keep the generic state for the UI, but still recognize a rule saved when there were several methods.
    public InputState IdentifiedState => SoleMethod is { } sole && sole.Language == Language && Mode != InputState.Unknown
        ? InputStates.ForMethod(sole, Mode.Mode()) : State;

    private InputState Mode
    {
        get
        {
            if (Layout == 0) return InputState.Unknown;
            if ((Language & 0x3FF) == 0x09) return InputState.EnglishKeyboard;
            if (!IsChineseLayout) return InputStates.ForLanguage(Language, InputStates.HasModes(Language) ? OtherMode : InputState.Unknown);
            if (Open is null) return InputState.Unknown;
            // Weasel flips its mode on every change of the open status, so only the conversion mode tells which one is on.
            if (Kind == ImeKind.Weasel && Conversion is not null)
                return (Conversion.Value & Native.IME_CMODE_NATIVE) != 0 ? InputState.Chinese : InputState.English;
            if (!Open.Value) return InputState.English;
            // WeChat Input ignores the conversion mode: it can read 0 right after a layout switch
            // while the IME still types Chinese, so only the open status counts.
            // Sogou does the same after a switch from another keyboard.
            if (Kind is ImeKind.WeChat or ImeKind.Sogou) return InputState.Chinese;
            if (Conversion is null) return InputState.Unknown;
            return (Conversion.Value & Native.IME_CMODE_NATIVE) != 0 ? InputState.Chinese : InputState.English;
        }
    }

    /// <summary>
    /// Japanese and Korean: closed is English. While open, the conversion mode can still ask for letters; full-width
    /// ones are neither what a rule for English nor what one for kana wants.
    /// </summary>
    private InputState OtherMode => Open switch
    {
        null => InputState.Unknown,
        false => InputState.English,
        _ when Conversion is not { } mode || (mode & Native.IME_CMODE_NATIVE) != 0 => InputState.Chinese,
        _ => (Conversion & Native.IME_CMODE_FULLSHAPE) != 0 ? InputState.Unknown : InputState.English,
    };
}

/// <summary>Reads and sets the input state of another process's window. Only Doubao ever needs a keystroke for it.</summary>
public sealed class ImeController
{
    private const uint MessageTimeoutMs = 120;
    private const int WeaselLoadTries = 12;
    private const int DoubaoShiftMs = 300;
    private readonly Dictionary<uint, ImeKind> _lastKind = []; // what each thread was last seen with, Other for other keyboards too
    private readonly Dictionary<uint, bool> _doubaoChinese = []; // the mode Doubao's own Shift key toggles, per thread
    private const int ChinesePunctuation = 0x400; // IME_CMODE_SYMBOL, on in Microsoft Pinyin's own Chinese mode

    /// <summary>The window that owns keyboard focus inside the foreground window.</summary>
    public static nint FocusTarget(nint foreground)
    {
        if (foreground == 0) return 0;
        uint thread = Native.GetWindowThreadProcessId(foreground, out uint framePid);
        nint focus = FocusOfThread(thread);
        if (focus != 0 && focus != foreground) return focus;

        // Store apps: the frame belongs to ApplicationFrameHost, the content window to the app itself.
        if (Native.ClassName(foreground) == "ApplicationFrameWindow")
        {
            nint core = 0;
            Native.EnumChildWindows(foreground, (child, _) =>
            {
                Native.GetWindowThreadProcessId(child, out uint pid);
                if (pid == framePid) return true;
                core = child;
                return false;
            }, 0);
            if (core != 0)
            {
                nint inner = FocusOfThread(Native.GetWindowThreadProcessId(core, out _));
                return inner != 0 ? inner : core;
            }
        }
        return focus != 0 ? focus : foreground;
    }

    private static nint FocusOfThread(uint thread)
    {
        var info = new Native.GUITHREADINFO { cbSize = Marshal.SizeOf<Native.GUITHREADINFO>() };
        return Native.GetGUIThreadInfo(thread, ref info) ? info.hwndFocus : 0;
    }

    /// <summary>
    /// After a switch to them, some input methods report a conversion mode that has nothing to do with what they type.
    /// Weasel starts over in Chinese, but reports whatever was left from before until the first key. Two flips of its
    /// mode bring the report up to date and leave the mode as it was.
    /// Doubao keeps its mode, and writing the conversion mode changes only its report, so write what it had before.
    /// </summary>
    public void Settle(nint target, CancellationToken cancel = default)
    {
        uint thread = Native.GetWindowThreadProcessId(target, out _);
        var kind = (Native.GetKeyboardLayout(thread) & 0x3FF) == 0x04 ? ChineseIme.Current : ImeKind.Other;
        if (_lastKind.Count > 500) { _lastKind.Clear(); _doubaoChinese.Clear(); }
        bool returned = _lastKind.TryGetValue(thread, out var last) && last != kind;
        _lastKind[thread] = kind;
        if (kind == ImeKind.Doubao)
        {
            if (returned) Control(target, Native.IMC_SETCONVERSIONMODE, _doubaoChinese.GetValueOrDefault(thread, true) ? Native.IME_CMODE_NATIVE : 0);
            else if (NativeMode(target) is { } chinese) _doubaoChinese[thread] = chinese;
        }
        if (kind != ImeKind.Weasel || !returned) return;
        // While it is still loading a flip changes nothing, so look for a difference between the two.
        for (int i = 0; i < WeaselLoadTries && !cancel.IsCancellationRequested; i++)
        {
            Flip(target);
            bool? first = NativeMode(target);
            Flip(target);
            if (first is null || NativeMode(target) != first) return;
            Thread.Sleep(25);
        }
    }

    private static void Flip(nint target)
    {
        if (Control(target, Native.IMC_GETOPENSTATUS, 0) is { } open) Control(target, Native.IMC_SETOPENSTATUS, open == 0 ? 1 : 0);
    }

    private static bool? NativeMode(nint target) =>
        Control(target, Native.IMC_GETCONVERSIONMODE, 0) is { } mode ? (mode & Native.IME_CMODE_NATIVE) != 0 : null;

    public ImeSnapshot Read(nint target)
    {
        nint layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(target, out _));
        nint? open = Control(target, Native.IMC_GETOPENSTATUS, 0);
        nint? conversion = Control(target, Native.IMC_GETCONVERSIONMODE, 0);
        int language = (int)(layout & 0xFFFF);
        var kind = (language & 0x3FF) == 0x04 ? ChineseIme.Current : ImeKind.Other;
        var methods = InputMethods.Enabled().Where(m => m.Id.Language == language).ToList();
        MethodId? sole = methods.Count == 1 && ((language & 0x3FF) == 0x04 || InputMethods.Active(20) == methods[0].Id)
            ? methods[0].Id : null;
        return new ImeSnapshot(layout, open is null ? null : open != 0, (int?)conversion, kind,
            methods.Count > 1 ? InputMethods.Active(20) : null, sole);
    }

    /// <summary>Brings the target to the wanted state and confirms it by reading back.</summary>
    public bool Apply(nint target, InputState wanted, CancellationToken cancel = default, InputTarget? origin = null)
    {
        if (wanted == InputState.Unknown || origin is { IsCurrent: false }) return false;
        Settle(target, cancel);
        if (Read(target).IdentifiedState.Meets(wanted)) return true;

        if (wanted.Method() is { } method)
        {
            if (!InputMethods.Enabled().Any(m => m.Id == method) || !SwitchMethod(target, method, cancel, origin)) return false;
            Settle(target, cancel);
            if (Read(target).IdentifiedState.Meets(wanted)) return true;
            if (wanted.Mode() == InputState.Unknown) return false;
        }
        var mode = wanted.Mode();
        int? language = wanted.General().Language(); // null for Chinese, where any region will do
        if (mode == InputState.Unknown || Read(target) is var now && (language is null ? !now.IsChineseLayout : now.Language != language))
        {
            nint layout = language is not null ? Layouts().FirstOrDefault(l => (int)(l & 0xFFFF) == language) : FindLayout(chinese: mode != InputState.Unknown);
            if (layout == 0 || !SwitchLayout(target, layout, cancel, origin)) return false;
            if (mode == InputState.Unknown) return true;
            Settle(target, cancel);
        }

        // A freshly activated IME can overwrite the mode once while it loads, so require it to hold.
        for (int attempt = 0; attempt < 6 && !cancel.IsCancellationRequested; attempt++)
        {
            if (!Read(target).IdentifiedState.Meets(wanted))
            {
                if (origin is { IsCurrent: false }) return false;
                if (language is null) SetMode(target, mode, cancel);
                else SetOtherMode(target, language.Value, mode);
            }
            Thread.Sleep(attempt == 0 ? 15 : 40);
            if (Read(target).IdentifiedState.Meets(wanted))
            {
                Thread.Sleep(25);
                if (Read(target).IdentifiedState.Meets(wanted)) return true;
            }
        }
        return false;
    }

    private static void SetMode(nint target, InputState wanted, CancellationToken cancel)
    {
        // Microsoft Pinyin expresses English through the conversion mode and must stay open. English is exactly 0:
        // with any other bit left on it goes back to Chinese by itself.
        // WeChat Input keeps the conversion mode constant and uses the open status instead. So does Sogou.
        bool chinese = wanted == InputState.Chinese;
        var kind = ChineseIme.Current;
        if (kind == ImeKind.Weasel)
        {
            if (NativeMode(target) == !chinese) Flip(target);
            return;
        }
        if (kind == ImeKind.Baidu)
        {
            // Writing the conversion mode changes only what it reports. Every opening starts in Chinese.
            Control(target, Native.IMC_SETOPENSTATUS, 0);
            if (chinese) Control(target, Native.IMC_SETOPENSTATUS, 1);
            return;
        }
        if (kind == ImeKind.Doubao)
        {
            // It types Chinese only when it is open and its own mode is Chinese. Nothing but its Shift key changes that mode.
            Control(target, Native.IMC_SETOPENSTATUS, chinese ? 1 : 0);
            if (!chinese || NativeMode(target) != false || !TapShift(target)) return;
            var clock = Stopwatch.StartNew(); // a second tap would undo the first
            while (NativeMode(target) != true && clock.ElapsedMilliseconds < DoubaoShiftMs && !cancel.IsCancellationRequested) Thread.Sleep(10);
            return;
        }
        if (kind == ImeKind.MicrosoftPinyin && !chinese) { Control(target, Native.IMC_SETCONVERSIONMODE, 0); return; }
        Control(target, Native.IMC_SETOPENSTATUS, chinese ? 1 : 0);
        if (chinese && kind is not (ImeKind.WeChat or ImeKind.Sogou) && Control(target, Native.IMC_GETCONVERSIONMODE, 0) is nint mode && (mode & Native.IME_CMODE_NATIVE) == 0)
            Control(target, Native.IMC_SETCONVERSIONMODE, mode | Native.IME_CMODE_NATIVE | ChinesePunctuation);
    }

    /// <summary>Japanese and Korean. A choice between kinds of kana, and between typing by romaji or kana, stays.</summary>
    private static void SetOtherMode(nint target, int language, InputState wanted)
    {
        nint? mode = Control(target, Native.IMC_GETCONVERSIONMODE, 0);
        foreach (var (command, value) in OtherModeWrites(language, wanted == InputState.Chinese, (int?)mode)) Control(target, command, value);
    }

    /// <summary>
    /// What to write, in this order. The previous version of Microsoft's Japanese input method expresses English as
    /// conversion mode 0 and then closes by itself. When it is closed in any other way it goes on typing letters after
    /// it is opened, even with its own key, though it reports kana, until the conversion mode has been 0.
    /// </summary>
    public static IReadOnlyList<(int Command, int Value)> OtherModeWrites(int language, bool native, int? mode)
    {
        bool korean = (language & 0x3FF) == 0x12;
        (int, int) open = (Native.IMC_SETOPENSTATUS, native ? 1 : 0);
        if (mode is not { } now) return [open];
        if (native && !korean)
            return [(Native.IMC_SETCONVERSIONMODE, 0), open,
                (Native.IMC_SETCONVERSIONMODE, (now & Native.IME_CMODE_NATIVE) != 0 ? now : now | Native.IME_CMODE_NATIVE | Native.IME_CMODE_FULLSHAPE)];
        if (!korean) return [(Native.IMC_SETCONVERSIONMODE, 0), open];
        if (native && (now & Native.IME_CMODE_NATIVE) == 0) return [open, (Native.IMC_SETCONVERSIONMODE, now | Native.IME_CMODE_NATIVE)];
        if (!native && (now & Native.IME_CMODE_NATIVE) != 0) return [open, (Native.IMC_SETCONVERSIONMODE, now & ~Native.IME_CMODE_NATIVE)];
        return [open];
    }

    /// <summary>Only into the window that has the focus, and never while the user holds a key that would turn it into a shortcut.</summary>
    private static bool TapShift(nint target)
    {
        var current = InputTarget.Current;
        if (current.Focus != target && current.Window != target || HotkeyListener.Held() != 0) return false;
        return KeyboardHook.Send([KeyboardHook.Input(0xA0, 0x2A, 0, KeyboardHook.Own), KeyboardHook.Input(0xA0, 0x2A, 2, KeyboardHook.Own)]);
    }

    private bool SwitchMethod(nint target, MethodId method, CancellationToken cancel, InputTarget? origin)
    {
        uint thread = Native.GetWindowThreadProcessId(target, out _);
        // Windows keeps calling a method active after a switch to another language's keyboard, and does nothing
        // when asked to activate it again, so change the language first.
        if ((Native.GetKeyboardLayout(thread) & 0xFFFF) != method.Language)
        {
            nint layout = Layouts().FirstOrDefault(l => (int)(l & 0xFFFF) == method.Language);
            if (layout == 0 || !SwitchLayout(target, layout, cancel, origin)) return false;
        }
        if (InputMethods.Active() != method && (origin is { IsCurrent: false } || !InputMethods.Activate(method))) return false;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 400 && !cancel.IsCancellationRequested)
        {
            if ((Native.GetKeyboardLayout(thread) & 0xFFFF) == method.Language && InputMethods.Active() == method) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    private bool SwitchLayout(nint target, nint layout, CancellationToken cancel, InputTarget? origin)
    {
        uint thread = Native.GetWindowThreadProcessId(target, out _);
        if (origin is { IsCurrent: false }) return false;
        Native.PostMessageW(target, Native.WM_INPUTLANGCHANGEREQUEST, 0, layout);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 400 && !cancel.IsCancellationRequested)
        {
            if ((Native.GetKeyboardLayout(thread) & 0xFFFF) == (layout & 0xFFFF)) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    public static nint FindLayout(bool chinese)
    {
        int language = chinese ? 0x04 : 0x09;
        return Layouts().FirstOrDefault(l => ((int)(l & 0xFFFF) & 0x3FF) == language);
    }

    public static nint[] Layouts()
    {
        var list = new nint[Native.GetKeyboardLayoutList(0, null)];
        Native.GetKeyboardLayoutList(list.Length, list);
        return list;
    }

    private static nint? Control(nint target, int command, nint value)
    {
        nint ime = Native.ImmGetDefaultIMEWnd(target);
        if (ime == 0) return null;
        nint ok = Native.SendMessageTimeoutW(ime, Native.WM_IME_CONTROL, command, value,
            Native.SMTO_ABORTIFHUNG, MessageTimeoutMs, out nint result);
        return ok == 0 ? null : result;
    }
}
