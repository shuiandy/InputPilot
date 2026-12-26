using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace InputPilot.Core.Input;

/// <summary>A thread with a Win32 message queue, which keyboard hooks and global hotkeys both need.</summary>
public sealed class MessageThread : IDisposable
{
    private const uint WmQuit = 0x0012, WmRun = 0x8000;

    private readonly ConcurrentQueue<Action> _work = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly Action<uint, nint>? _onMessage;
    private readonly Action<Exception>? _onError;
    private readonly Action? _onExit;
    private readonly Thread _thread;
    private uint _id;

    public MessageThread(string name, Action<uint, nint>? onMessage = null, Action<Exception>? onError = null, Action? onExit = null)
    {
        (_onMessage, _onError, _onExit) = (onMessage, onError, onExit);
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.Start();
        _ready.Wait();
    }

    public void Post(Action work)
    {
        _work.Enqueue(work);
        PostThreadMessageW(_id, WmRun, 0, 0);
    }

    private void Run()
    {
        _id = GetCurrentThreadId();
        PeekMessageW(out _, 0, 0, 0, 0); // creates the queue, so nothing posted from now on is lost
        _ready.Set();
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            try
            {
                if (msg.message == WmRun) { while (_work.TryDequeue(out var work)) work(); }
                else _onMessage?.Invoke(msg.message, msg.wParam);
            }
            catch (Exception e) { _onError?.Invoke(e); }
        }
        try { _onExit?.Invoke(); }
        catch (Exception e) { _onError?.Invoke(e); }
    }

    public void Dispose()
    {
        PostThreadMessageW(_id, WmQuit, 0, 0);
        _thread.Join(1000);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
