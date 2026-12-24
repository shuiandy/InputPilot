using System.Runtime.InteropServices;
using InputPilot.Core.Browser;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Input;
using InputPilot.Core.Interop;
using InputPilot.Core.Terminal;

namespace InputPilot.Core.Engine;

/// <param name="Controllable">False when the window did not answer, usually because it runs as administrator.</param>
/// <param name="Announce">True when the indicator should show: the place or the state just changed.</param>
public sealed record EngineStatus(InputContext Context, InputState State, bool Controllable, bool Announce, nint Target);

/// <summary>
/// Watches the foreground window and applies the policy. One thread receives window events, another does the
/// work, so a slow target window can delay a switch but never event delivery or the UI.
/// </summary>
public sealed class SwitchEngine : IDisposable
{
    private const uint EventForeground = 0x0003, EventFocus = 0x8005, EventNameChange = 0x800C;
    private const int ActivePollMs = 150, IdlePollMs = 1000;

    private readonly ConfigStore _config;
    private readonly ImeController _ime = new();
    private readonly SwitchPolicy _policy = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly CancellationTokenSource _stop = new();
    private readonly Native.WinEventProc _onEvent;
    private Thread? _events, _worker;
    private uint _eventThreadId;
    private readonly PunctuationFilter _punctuation;
    private volatile bool _reset;
    private int _requested;
    private readonly Lock _stateGate = new();
    private InputState _state, _stateBefore;
    private long _stateChangedAt;
    private bool? _capsLock;

    public SwitchEngine(ConfigStore config)
    {
        _config = config;
        _onEvent = OnWinEvent;
        _punctuation = new PunctuationFilter(e => Failed?.Invoke(e));
    }

    /// <summary>Raised on the worker thread.</summary>
    public event Action<EngineStatus>? StatusChanged;
    public event Action<Exception>? Failed;
    /// <summary>Raised on the worker thread with the new Caps Lock setting.</summary>
    public event Action<bool>? CapsLockChanged;

    public void Start()
    {
        _config.Changed += OnConfigChanged;
        _events = new Thread(EventLoop) { IsBackground = true, Name = "InputPilot.Events" };
        _worker = new Thread(WorkLoop) { IsBackground = true, Name = "InputPilot.Worker" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _events.Start();
        _worker.Start();
    }

    /// <summary>Switches the program in front, as the user's own choice. Works while automatic switching is paused.</summary>
    public void Request(InputState state)
    {
        Interlocked.Exchange(ref _requested, (int)state);
        _signal.Set();
    }

    /// <summary>Carries out a shortcut that switches the state. False for one that does something else.</summary>
    /// <param name="since">When its keys went down; what the IME did because of them does not count.</param>
    public bool Run(ShortcutAction action, long since)
    {
        if (action == ShortcutAction.ToggleEnabled) return false;
        if (action != ShortcutAction.Cycle) { Request((InputState)(int)action); return true; }
        var cycle = _config.Current.Cycle;
        if (cycle.Count == 0) return true;
        InputState now;
        lock (_stateGate) now = _stateChangedAt >= since ? _stateBefore : _state;
        if ((InputState)Volatile.Read(ref _requested) is var pending and not InputState.Unknown) now = pending;
        Request(cycle[(cycle.ToList().FindIndex(s => now.Meets(s)) + 1) % cycle.Count]);
        return true;
    }

    private void Remember(InputState state)
    {
        lock (_stateGate)
            if (state != _state) (_stateBefore, _state, _stateChangedAt) = (_state, state, Environment.TickCount64);
    }

    private void OnConfigChanged() { _reset = true; _signal.Set(); }

    private void EventLoop()
    {
        _eventThreadId = GetCurrentThreadId();
        nint[] hooks =
        [
            Native.SetWinEventHook(EventForeground, EventForeground, 0, _onEvent, 0, 0, 2),
            Native.SetWinEventHook(EventFocus, EventFocus, 0, _onEvent, 0, 0, 2),
            Native.SetWinEventHook(EventNameChange, EventNameChange, 0, _onEvent, 0, 0, 2),
        ];
        while (GetMessageW(out _, 0, 0, 0) > 0) { }
        foreach (nint hook in hooks) Native.UnhookWinEvent(hook);
    }

    private void OnWinEvent(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // Every control in the system reports name changes; only the foreground window's title matters (tab switches).
        if (evt == EventNameChange && (idObject != 0 || hwnd != Native.GetForegroundWindow())) return;
        _signal.Set();
    }

    private void WorkLoop()
    {
        var resolver = new ContextResolver(new AddressBarReader(), new TerminalReader());
        EngineStatus? last = null;
        while (!_stop.IsCancellationRequested)
        {
            try { last = Step(resolver, last); }
            catch (Exception e) { Failed?.Invoke(e); }
            _signal.WaitOne(Native.IdleMilliseconds() < 5000 ? ActivePollMs : IdlePollMs);
        }
    }

    private EngineStatus? Step(ContextResolver resolver, EngineStatus? last)
    {
        var config = _config.Current;
        if (_reset) { _reset = false; _policy.Reset(); }
        bool caps = (GetKeyState(0x14) & 1) != 0;
        if (_capsLock is { } before && before != caps) CapsLockChanged?.Invoke(caps);
        _capsLock = caps;
        if (resolver.Resolve(Native.GetForegroundWindow(), config.Terminal.Any(r => r.Enabled)) is not { } context) return last;

        nint target = ImeController.FocusTarget(context.Window);
        long now = Environment.TickCount64;
        bool entered = _policy.IsNewPlace(context, config);
        InputState? wanted = entered ? _policy.Enter(context, config, now) : null;
        if (config.Enabled && wanted is { } state) _ime.Apply(target, state, _stop.Token);

        var current = _ime.Read(target).State;
        if (_policy.Observe(current, Environment.TickCount64) is { } again && config.Enabled)
        {
            _ime.Apply(target, again, _stop.Token);
            current = _ime.Read(target).State;
        }

        var requested = (InputState)Interlocked.Exchange(ref _requested, 0);
        if (requested != InputState.Unknown)
        {
            // Some IMEs switch by themselves when Shift is released, so act after the shortcut's keys are up.
            for (int i = 0; i < 150 && ModifierDown(); i++) Thread.Sleep(10);
            _policy.Choose(requested, Environment.TickCount64);
            _ime.Apply(target, requested, _stop.Token);
            current = _ime.Read(target).State;
            _policy.Observe(current, Environment.TickCount64);
        }

        Remember(current);

        bool punctuation = config.Enabled && current.General() == InputState.Chinese && config.App(context.Process)?.EnglishPunctuation == true;
        _punctuation.SetWindow(punctuation ? context.Window : 0);

        bool announce = entered || requested != InputState.Unknown || last?.State != current;
        var status = new EngineStatus(context, current, current != InputState.Unknown, announce, target);
        if (announce || last?.Context != context) StatusChanged?.Invoke(status);
        return status;
    }

    private static bool ModifierDown() => GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0;

    public void Dispose()
    {
        _config.Changed -= OnConfigChanged;
        _stop.Cancel();
        _signal.Set();
        if (_eventThreadId != 0) PostThreadMessageW(_eventThreadId, 0x0012, 0, 0);
        _worker?.Join(2000);
        _events?.Join(2000);
        _punctuation.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
}
