using System.Drawing;
using System.Runtime.InteropServices;
using InputPilot.Core.Interop;

namespace InputPilot.Core.Ime;

public static class CaretLocator
{
    private const uint ObjIdCaret = 0xFFFFFFF8;
    private static readonly Guid IAccessible = new("618736E0-3C3D-11CF-810C-00AA00389B71");

    /// <summary>Screen rectangle of the text caret, or null when the program does not expose one.</summary>
    public static Rectangle? Find(nint target)
    {
        var info = new Native.GUITHREADINFO { cbSize = Marshal.SizeOf<Native.GUITHREADINFO>() };
        uint thread = Native.GetWindowThreadProcessId(target, out _);
        if (Native.GetGUIThreadInfo(thread, ref info) && info.hwndCaret != 0 && info.rcCaret.Bottom > info.rcCaret.Top)
        {
            var origin = new Native.POINT { X = info.rcCaret.Left, Y = info.rcCaret.Top };
            ClientToScreen(info.hwndCaret, ref origin);
            return new Rectangle(origin.X, origin.Y,
                Math.Max(1, info.rcCaret.Right - info.rcCaret.Left), info.rcCaret.Bottom - info.rcCaret.Top);
        }
        return FromAccessibility(target); // Chromium and Electron draw their own caret but publish it this way
    }

    private static unsafe Rectangle? FromAccessibility(nint target)
    {
        if (AccessibleObjectFromWindow(target, ObjIdCaret, IAccessible, out nint accessible) != 0 || accessible == 0) return null;
        try
        {
            const int accLocationSlot = 22;
            var call = (delegate* unmanaged[Stdcall]<nint, int*, int*, int*, int*, Variant*, int>)(*(void***)accessible)[accLocationSlot];
            int x, y, width, height;
            var self = new Variant { Type = 3 }; // VT_I4, CHILDID_SELF; a VARIANT argument travels by address on x64
            if (call(accessible, &x, &y, &width, &height, &self) != 0 || height <= 0 || (x == 0 && y == 0)) return null;
            return new Rectangle(x, y, Math.Max(1, width), height);
        }
        finally { Marshal.Release(accessible); }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public int Value; }

    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref Native.POINT point);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(nint hwnd, uint id, in Guid iid, out nint accessible);
}
