using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Interop;

namespace InputPilot.Core.Ime;

public enum InputState { Unknown, Chinese, English, EnglishKeyboard }

/// <summary>Raw IME values. A null means the window did not answer, e.g. because it runs elevated.</summary>
public readonly record struct ImeSnapshot(nint Layout, bool? Open, int? Conversion, ImeKind Kind = ImeKind.Other)
{
    public int Language => (int)(Layout & 0xFFFF);
    public bool IsChineseLayout => (Language & 0x3FF) == 0x04;

    public InputState State
    {
        get
        {
            if (!IsChineseLayout) return InputState.EnglishKeyboard;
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
        return new ImeSnapshot(layout, open is null ? null : open != 0, (int?)conversion, ChineseIme.Current);
    }

    /// <summary>Brings the target to the wanted state and confirms it by reading back.</summary>
    public bool Apply(nint target, InputState wanted, CancellationToken cancel = default)
    {
        if (wanted == InputState.Unknown) return false;
        if (Read(target).State == wanted) return true;

        if (wanted == InputState.EnglishKeyboard)
        {
            nint english = FindLayout(chinese: false);
            return english != 0 && SwitchLayout(target, english, cancel);
        }

        if (!Read(target).IsChineseLayout)
        {
            nint chinese = FindLayout(chinese: true);
            if (chinese == 0 || !SwitchLayout(target, chinese, cancel)) return false;
        }

        // A freshly activated IME can overwrite the mode once while it loads, so require it to hold.
        for (int attempt = 0; attempt < 6 && !cancel.IsCancellationRequested; attempt++)
        {
            if (Read(target).State != wanted) SetMode(target, wanted);
            Thread.Sleep(attempt == 0 ? 15 : 40);
            if (Read(target).State == wanted)
            {
                Thread.Sleep(25);
                if (Read(target).State == wanted) return true;
            }
        }
        return false;
    }

    private static void SetMode(nint target, InputState wanted)
    {
        if (wanted == InputState.Chinese)
        {
            Control(target, Native.IMC_SETOPENSTATUS, 1);
            if (ChineseIme.Current != ImeKind.WeChat && Control(target, Native.IMC_GETCONVERSIONMODE, 0) is nint mode && (mode & Native.IME_CMODE_NATIVE) == 0)
                Control(target, Native.IMC_SETCONVERSIONMODE, mode | Native.IME_CMODE_NATIVE);
            return;
        }

        // Microsoft Pinyin expresses English through the conversion mode and must stay open;
        // WeChat Input keeps the conversion mode constant and uses the open status instead.
        if (ChineseIme.Current == ImeKind.MicrosoftPinyin)
        {
            nint mode = Control(target, Native.IMC_GETCONVERSIONMODE, 0) ?? 0;
            Control(target, Native.IMC_SETCONVERSIONMODE, mode & ~(nint)Native.IME_CMODE_NATIVE);
        }
        else
        {
            Control(target, Native.IMC_SETOPENSTATUS, 0);
        }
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
        int count = Native.GetKeyboardLayoutList(0, null);
        var list = new nint[count];
        Native.GetKeyboardLayoutList(count, list);
        int language = chinese ? 0x04 : 0x09;
        return list.FirstOrDefault(l => ((int)(l & 0xFFFF) & 0x3FF) == language);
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
