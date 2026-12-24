using System.Runtime.InteropServices;

namespace InputPilot.Services;

/// <summary>A hidden or layered Win32 window with its own thread and message loop.</summary>
public abstract class Win32Window : IDisposable
{
    protected delegate nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam);
    protected const uint WM_DESTROY = 0x0002, WM_CLOSE = 0x0010, WM_TIMER = 0x0113, WM_APP = 0x8000;

    private readonly WndProc _proc; // the OS keeps this pointer, so the delegate must stay referenced
    private readonly ManualResetEventSlim _ready = new();
    private readonly string _name;
    private readonly uint _exStyle, _style;
    private Thread? _thread;

    protected Win32Window(string name, uint style, uint exStyle)
    {
        (_name, _style, _exStyle) = (name, style, exStyle);
        _proc = Dispatch;
    }

    protected nint Handle { get; private set; }

    protected void StartThread()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = _name };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(3000);
    }

    protected virtual void OnCreated() { }
    protected virtual void OnClosing() { }
    protected abstract nint? OnMessage(uint msg, nint wParam, nint lParam);

    private void Run()
    {
        try
        {
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hInstance = GetModuleHandleW(null), lpszClassName = _name,
            };
            RegisterClassExW(ref wc);
            Handle = CreateWindowExW(_exStyle, _name, _name, _style, 0, 0, 0, 0, 0, 0, wc.hInstance, 0);
            OnCreated();
            _ready.Set();
            while (GetMessageW(out var msg, 0, 0, 0) > 0) { TranslateMessage(in msg); DispatchMessageW(in msg); }
        }
        catch (Exception e) { Log.Write(_name, e); }
        finally { _ready.Set(); }
    }

    private nint Dispatch(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (msg == WM_CLOSE) { OnClosing(); DestroyWindow(hwnd); return 0; }
            if (msg == WM_DESTROY) { PostQuitMessage(0); return 0; }
            if (hwnd == Handle && OnMessage(msg, wParam, lParam) is { } result) return result;
        }
        catch (Exception e) { Log.Write(_name, e); }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public virtual void Dispose()
    {
        if (Handle != 0) PostMessageW(Handle, WM_CLOSE, 0, 0);
        _thread?.Join(1000);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize; public uint style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public nint hIconSm;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y, extra; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(in MSG msg);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(in MSG msg);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("user32.dll")] protected static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] protected static extern nint SetTimer(nint hwnd, nint id, uint ms, nint proc);
    [DllImport("user32.dll")] protected static extern bool KillTimer(nint hwnd, nint id);
}
