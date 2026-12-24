using System.Runtime.InteropServices;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;

namespace InputPilot.Core.Input;

/// <summary>Both the foreground frame and the control receiving keystrokes must still be the same.</summary>
public readonly record struct InputTarget(nint Window, nint Focus)
{
    public static InputTarget Current
    {
        get
        {
            nint window = Native.GetForegroundWindow();
            var info = new Native.GUITHREADINFO { cbSize = Marshal.SizeOf<Native.GUITHREADINFO>() };
            return window != 0 && Native.GetGUIThreadInfo(0, ref info) && window == Native.GetForegroundWindow()
                ? new(window, info.hwndFocus != 0 ? info.hwndFocus : window) : default;
        }
    }

    public bool IsCurrent => Window != 0 && this == Current;
}

internal sealed record ShortcutRequest(InputState State, InputTarget Target, long At)
{
    public bool ValidFor(InputTarget target, long now) => Target.Window != 0 && Target == target && now - At is >= 0 and <= 1500;
}
