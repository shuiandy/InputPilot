using System.ComponentModel;
using System.Runtime.InteropServices;

namespace InputPilot.Core.Input;

/// <summary>A low-level keyboard hook. Create and dispose it on a thread with a message loop.</summary>
public sealed class KeyboardHook : IDisposable
{
    /// <summary>Marks the unused key we press so that a lone modifier no longer looks alone. All our hooks ignore it.</summary>
    public const nint Mask = 0x4950504D;
    /// <summary>Marks what the punctuation filter types.</summary>
    public const nint Own = 0x49505054;
    private const ushort F24 = 0x87;

    [StructLayout(LayoutKind.Sequential)]
    public struct Key { public uint Vk, Scan, Flags, Time; public nint Extra; }

    /// <summary>Returns true to swallow the key.</summary>
    public delegate bool Handler(bool down, in Key key);

    private readonly HookProc _proc; // Windows keeps this pointer, so the delegate must stay referenced
    private readonly nint _hook;

    public KeyboardHook(Handler handler, Action<Exception>? onError)
    {
        _proc = (int code, nint message, ref Key key) =>
        {
            if (code >= 0)
                try { if (handler(message is 0x0100 or 0x0104, in key)) return 1; }
                catch (Exception e) { onError?.Invoke(e); }
            return CallNextHookEx(0, code, message, ref key);
        };
        _hook = SetWindowsHookExW(13, _proc, GetModuleHandleW(null), 0);
        if (_hook == 0) throw new Win32Exception();
    }

    public void Dispose() => UnhookWindowsHookEx(_hook);

    public static void SendMask() => Send([Input(F24, 0x76, 0, Mask), Input(F24, 0x76, 2, Mask)]);

    public static bool Send(List<INPUT> inputs) => SendCount(inputs) > 0;

    public static int SendCount(List<INPUT> inputs) => (int)SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<INPUT>());

    public static INPUT Input(ushort vk, ushort scan, uint flags, nint extra) =>
        new() { type = 1, key = new KEYBDINPUT { vk = vk, scan = scan, flags = flags, extra = extra } };

    private delegate nint HookProc(int code, nint message, ref Key key);
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public nint extra; private readonly long _unionPadding; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public KEYBDINPUT key; }
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, ref Key key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
}
