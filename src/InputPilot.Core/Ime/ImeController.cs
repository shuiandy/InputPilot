using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Interop;

namespace InputPilot.Core.Ime;

public enum InputState { Unknown, Chinese, English, EnglishKeyboard }

/// <summary>Raw IME values. A null means the window did not answer, e.g. because it runs elevated.</summary>
/// <param name="Method">The input method in use, set only when its language has several.</param>
public readonly record struct ImeSnapshot(nint Layout, bool? Open, int? Conversion, ImeKind Kind = ImeKind.Other, MethodId? Method = null)
{
    public int Language => (int)(Layout & 0xFFFF);
    public bool IsChineseLayout => (Language & 0x3FF) == 0x04;

    public InputState State => (Method, Mode) is ({ } method, not InputState.Unknown and var mode) && method.Language == Language
        ? InputStates.ForMethod(method, IsChineseLayout ? mode : InputState.Unknown) : Mode;

    private InputState Mode
    {
        get
        {
            if (Layout == 0) return InputState.Unknown;
            if ((Language & 0x3FF) == 0x09) return InputState.EnglishKeyboard;
            if (!IsChineseLayout) return InputStates.ForLanguage(Language);
            if (Open is null) return InputState.Unknown;
            if (!Open.Value) return InputState.English;
            // WeChat Input ignores the conversion mode: it can read 0 right after a layout switch
            // while the IME still types Chinese, so only the open status counts.
            if (Kind == ImeKind.WeChat) return InputState.Chinese;
            if (Conversion is null) return InputState.Unknown;
            return (Conversion.Value & Native.IME_CMODE_NATIVE) != 0 ? InputState.Chinese : InputState.English;
        }
    }
}

/// <summary>Reads and sets the input state of another process's window without synthesizing any keystroke.</summary>
public sealed class ImeController
{
    private const uint MessageTimeoutMs = 120;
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

    public ImeSnapshot Read(nint target)
    {
        nint layout = Native.GetKeyboardLayout(Native.GetWindowThreadProcessId(target, out _));
        nint? open = Control(target, Native.IMC_GETOPENSTATUS, 0);
        nint? conversion = Control(target, Native.IMC_GETCONVERSIONMODE, 0);
        return new ImeSnapshot(layout, open is null ? null : open != 0, (int?)conversion, ChineseIme.Current,
            InputMethods.Choices((int)(layout & 0xFFFF)).Count > 0 ? InputMethods.Active(20) : null); // just read for the kind
    }

    /// <summary>Brings the target to the wanted state and confirms it by reading back.</summary>
    public bool Apply(nint target, InputState wanted, CancellationToken cancel = default)
    {
        if (wanted == InputState.Unknown) return false;
        if (Read(target).State.Meets(wanted)) return true;

        if (wanted.Method() is { } method)
        {
            if (!SwitchMethod(target, method, cancel)) return false;
            if (Read(target).State == wanted) return true;
            if ((method.Language & 0x3FF) != 0x04) return false;
        }
        if (wanted == InputState.EnglishKeyboard || wanted.Language() is not null)
        {
            nint layout = wanted.Language() is { } language ? Layouts().FirstOrDefault(l => (int)(l & 0xFFFF) == language) : FindLayout(chinese: false);
            return layout != 0 && SwitchLayout(target, layout, cancel);
        }

        var mode = wanted.General();
        if (!Read(target).IsChineseLayout)
        {
            nint chinese = FindLayout(chinese: true);
            if (chinese == 0 || !SwitchLayout(target, chinese, cancel)) return false;
        }

        // A freshly activated IME can overwrite the mode once while it loads, so require it to hold.
        for (int attempt = 0; attempt < 6 && !cancel.IsCancellationRequested; attempt++)
        {
            if (!Read(target).State.Meets(wanted)) SetMode(target, mode);
            Thread.Sleep(attempt == 0 ? 15 : 40);
            if (Read(target).State.Meets(wanted))
            {
                Thread.Sleep(25);
                if (Read(target).State.Meets(wanted)) return true;
            }
        }
        return false;
    }

    private static void SetMode(nint target, InputState wanted)
    {
        // Microsoft Pinyin expresses English through the conversion mode and must stay open. English is exactly 0:
        // with any other bit left on it goes back to Chinese by itself.
        // WeChat Input keeps the conversion mode constant and uses the open status instead.
        bool chinese = wanted == InputState.Chinese;
        var kind = ChineseIme.Current;
        if (kind == ImeKind.MicrosoftPinyin && !chinese) { Control(target, Native.IMC_SETCONVERSIONMODE, 0); return; }
        Control(target, Native.IMC_SETOPENSTATUS, chinese ? 1 : 0);
        if (chinese && kind != ImeKind.WeChat && Control(target, Native.IMC_GETCONVERSIONMODE, 0) is nint mode && (mode & Native.IME_CMODE_NATIVE) == 0)
            Control(target, Native.IMC_SETCONVERSIONMODE, mode | Native.IME_CMODE_NATIVE | ChinesePunctuation);
    }

    private bool SwitchMethod(nint target, MethodId method, CancellationToken cancel)
    {
        uint thread = Native.GetWindowThreadProcessId(target, out _);
        // Windows keeps calling a method active after a switch to another language's keyboard, and does nothing
        // when asked to activate it again, so change the language first.
        if ((Native.GetKeyboardLayout(thread) & 0xFFFF) != method.Language)
        {
            nint layout = Layouts().FirstOrDefault(l => (int)(l & 0xFFFF) == method.Language);
            if (layout == 0 || !SwitchLayout(target, layout, cancel)) return false;
        }
        if (InputMethods.Active() != method && !InputMethods.Activate(method)) return false;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 400 && !cancel.IsCancellationRequested)
        {
            if ((Native.GetKeyboardLayout(thread) & 0xFFFF) == method.Language && InputMethods.Active() == method) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    private bool SwitchLayout(nint target, nint layout, CancellationToken cancel)
    {
        uint thread = Native.GetWindowThreadProcessId(target, out _);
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
