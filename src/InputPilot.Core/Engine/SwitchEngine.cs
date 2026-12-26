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
    private readonly ManualResetEventSlim _eventReady = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Native.WinEventProc _onEvent;
    private Thread? _events, _worker;
    private volatile uint _eventThreadId;
    private readonly PunctuationFilter _punctuation;
    private readonly ShiftWatcher _shift;
    private ShortcutRequest? _requested;
    private bool _hidden, _always;
    private bool _unannounced; // a new place or a shortcut whose step was cut short by a change of focus
    private readonly Lock _stateGate = new();
    private InputState _state, _stateBefore;
    private long _stateChangedAt;
    private bool? _capsLock;

    public SwitchEngine(ConfigStore config)
    {
        _config = config;
        _onEvent = OnWinEvent;
        _punctuation = new PunctuationFilter(e => Failed?.Invoke(e));
        _shift = new ShiftWatcher(target => Request(InputState.Chinese, target), e => Failed?.Invoke(e));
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
        _eventReady.Wait(2000);
        _worker.Start();
    }

    /// <summary>Switches the program in front, as the user's own choice. Works while automatic switching is paused.</summary>
    private void Request(InputState state, InputTarget target)
    {
        if (!target.IsCurrent) return;
        Native.GetWindowThreadProcessId(target.Window, out uint pid);
        if (pid == 0 || pid == Environment.ProcessId) return;
        Interlocked.Exchange(ref _requested, new ShortcutRequest(state, target, Environment.TickCount64));
        _signal.Set();
    }

    /// <summary>Carries out a shortcut that switches the state. False for one that does something else.</summary>
    /// <param name="since">When its keys went down; what the IME did because of them does not count.</param>
    public bool Run(ShortcutAction action, long since, InputTarget? origin = null)
    {
        if (action == ShortcutAction.ToggleEnabled) return false;
        var target = origin ?? InputTarget.Current;
        if (action != ShortcutAction.Cycle) { Request((InputState)(int)action, target); return true; }
        var cycle = _config.Current.Cycle;
        if (cycle.Count == 0) return true;
        InputState now;
        lock (_stateGate) now = _stateChangedAt >= since ? _stateBefore : _state;
        if (Volatile.Read(ref _requested) is { } pending && pending.ValidFor(target, Environment.TickCount64)) now = pending.State;
        Request(cycle[(cycle.ToList().FindIndex(s => now.Meets(s)) + 1) % cycle.Count], target);
        return true;
    }

    private void Remember(InputState state)
    {
        lock (_stateGate)
            if (state != _state) (_stateBefore, _state, _stateChangedAt) = (_state, state, Environment.TickCount64);
    }

    private void OnConfigChanged()
    {
        if (!_config.Current.Enabled) _punctuation.Cancel();
        _signal.Set();
    }

    private void EventLoop()
    {
        _eventThreadId = GetCurrentThreadId();
        PeekMessageW(out _, 0, 0, 0, 0);
        _eventReady.Set();
        nint[] hooks =
        [
            Native.SetWinEventHook(EventForeground, EventForeground, 0, _onEvent, 0, 0, 2),
            Native.SetWinEventHook(EventFocus, EventFocus, 0, _onEvent, 0, 0, 2),
            Native.SetWinEventHook(EventNameChange, EventNameChange, 0, _onEvent, 0, 0, 2),
        ];
        while (GetMessageW(out _, 0, 0, 0) > 0) { }
        foreach (nint hook in hooks) if (hook != 0) Native.UnhookWinEvent(hook);
    }

    private void OnWinEvent(nint hook, uint evt, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // Every control in the system reports name changes; only the foreground window's title matters (tab switches).
        if (evt == EventNameChange && (idObject != 0 || hwnd != Native.GetForegroundWindow())) return;
        if (evt == EventForeground || evt == EventFocus)
        {
            _punctuation.CheckFocus();
            if (Volatile.Read(ref _requested) is { } request && !request.Target.IsCurrent)
                Interlocked.CompareExchange(ref _requested, null, request);
        }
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
        bool caps = (GetKeyState(0x14) & 1) != 0;
        if (_capsLock is { } before && before != caps) CapsLockChanged?.Invoke(caps);
        _capsLock = caps;
        var focus = InputTarget.Current;
        if (resolver.Resolve(focus.Window, config.Terminal.Any(r => r.Enabled)) is not { } context || !focus.IsCurrent)
        {
            if (Volatile.Read(ref _requested) is { } invalid && invalid.Target == focus)
                Interlocked.CompareExchange(ref _requested, null, invalid);
            _punctuation.CheckFocus();
            return last;
        }

        nint target = ImeController.FocusTarget(context.Window);
        _ime.Settle(target, _stop.Token);
        long now = Environment.TickCount64;
        bool entered = _policy.IsNewPlace(context, config);
        InputState? wanted = entered ? _policy.Enter(context, config, now) : null;
        _unannounced |= entered;
        if (config.Enabled && wanted is { } state) _ime.Apply(target, state, _stop.Token, focus);

        var reading = _ime.Read(target);
        if (!focus.IsCurrent) return last;
        if (_policy.Observe(reading.State, Environment.TickCount64, reading.IdentifiedState) is { } again)
        {
            _ime.Apply(target, again, _stop.Token, focus);
            reading = _ime.Read(target);
        }

        if (!focus.IsCurrent) return last;
        if (Volatile.Read(ref _requested) is { } request && request.ValidFor(focus, Environment.TickCount64))
        {
            // Some IMEs switch by themselves when Shift is released, so act after the shortcut's keys are up.
            while (ModifierDown() && request.ValidFor(InputTarget.Current, Environment.TickCount64)
                && ReferenceEquals(Volatile.Read(ref _requested), request) && !_stop.IsCancellationRequested) Thread.Sleep(10);
            if (ReferenceEquals(Interlocked.CompareExchange(ref _requested, null, request), request)
                && request.ValidFor(InputTarget.Current, Environment.TickCount64) && !_stop.IsCancellationRequested)
            {
                _unannounced = true;
                _policy.Choose(request.State, Environment.TickCount64);
                _ime.Apply(target, request.State, _stop.Token, focus);
                reading = _ime.Read(target);
                if (focus.IsCurrent) _policy.Observe(reading.State, Environment.TickCount64, reading.IdentifiedState);
            }
        }

        if (!focus.IsCurrent) return last;
        Remember(reading.IdentifiedState);
        var current = reading.State;

        var app = config.App(context.Process);
        bool punctuation = config.Enabled && current.General() == InputState.Chinese && app?.EnglishPunctuation == true;
        if (punctuation && ReferenceEquals(config, _config.Current)) _punctuation.SetTarget(focus, reading.Kind);
        else _punctuation.Cancel();
        _shift.Watch(reading.Kind == ImeKind.Doubao && reading is { IsChineseLayout: true, Open: false } && !ShiftIsShortcut(config) ? focus : null);

        bool hidden = app?.HideIndicator == true || config.Indicator == IndicatorPosition.Off;
        bool announce = _unannounced || last?.State != current || hidden != _hidden || config.IndicatorAlways != _always;
        (_hidden, _always, _unannounced) = (hidden, config.IndicatorAlways, false);
        var status = new EngineStatus(context, current, current != InputState.Unknown, announce, target);
        if (announce || last?.Context != context) StatusChanged?.Invoke(status);
        return status;
    }

    private static bool ShiftIsShortcut(AppConfig config) => config.Shortcuts.Any(s => ModifierTap.Parse(s.Keys) is
        { Keys: Modifiers.LShift or Modifiers.RShift });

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
        _shift.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
}
