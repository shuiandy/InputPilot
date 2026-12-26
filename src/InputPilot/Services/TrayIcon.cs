using System.Runtime.InteropServices;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Languages;

namespace InputPilot.Services;

/// <summary>Notification-area icon. Callbacks arrive on the tray thread.</summary>
public sealed class TrayIcon : Win32Window
{
    private const uint Callback = WM_APP + 1, UpdateTipMessage = WM_APP + 2;
    private const int CmdOpen = 1, CmdToggle = 2, CmdExit = 3, CmdPunctuation = 7, CmdIndicator = 8, CmdClear = 9, CmdState = 10;
    private uint _taskbarCreated;
    private nint _icon;

    // A hidden top-level window rather than a message-only one, which would miss the TaskbarCreated broadcast.
    public TrayIcon() : base("InputPilot.Tray", 0, 0x80) { }

    public required Action Open { get; init; }
    public required Action Exit { get; init; }
    public required ConfigStore Config { get; init; }
    public required Func<InputContext?> Program { get; init; }

    public void Start() => StartThread();

    protected override void OnCreated()
    {
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        ChangeWindowMessageFilterEx(Handle, _taskbarCreated, 1, 0); // Explorer's messages do not reach an elevated window otherwise
        ChangeWindowMessageFilterEx(Handle, Callback, 1, 0);
        _icon = LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "Assets", "inputpilot.ico"), 1,
            GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
        Config.Changed += OnConfigChanged;
        AddOrRetry();
    }

    private void OnConfigChanged() => PostMessageW(Handle, UpdateTipMessage, 0, 0);

    protected override void OnClosing()
    {
        Config.Changed -= OnConfigChanged;
        var data = Data();
        Shell_NotifyIconW(2, ref data);
        if (_icon != 0) DestroyIcon(_icon);
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == _taskbarCreated && msg != 0) { AddOrRetry(); return 0; }
        if (msg == WM_TIMER) { AddOrRetry(); return 0; }
        if (msg == UpdateTipMessage) { UpdateTip(); return 0; }
        if (msg != Callback) return null;
        switch ((uint)(lParam & 0xFFFF))
        {
            case 0x0202: Open(); break;      // left button up
            case 0x0205: ShowMenu(); break;  // right button up
        }
        return 0;
    }

    /// <summary>At logon and after an Explorer restart the taskbar may not be ready, so keep trying.</summary>
    private void AddOrRetry()
    {
        var data = Data();
        data.uFlags = 1 | 2 | 4;
        if (Shell_NotifyIconW(0, ref data) || Shell_NotifyIconW(1, ref data)) KillTimer(Handle, 1);
        else SetTimer(Handle, 1, 2000, 0);
    }

    private void UpdateTip()
    {
        var data = Data();
        data.uFlags = 4; // NIF_TIP
        Shell_NotifyIconW(1, ref data);
    }

    private NOTIFYICONDATA Data() => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = Handle, uID = 1, uCallbackMessage = Callback, hIcon = _icon,
        szTip = Config.Current.Enabled ? "InputPilot" : Texts.Get("tray.tipPaused"), szInfo = "", szInfoTitle = "",
    };

    private void ShowMenu()
    {
        var config = Config.Current;
        var program = Program();
        var choices = Labels.States;
        nint menu = CreatePopupMenu(), states = 0;
        bool attached = false;
        try
        {
            if (program is not null)
            {
                states = CreatePopupMenu();
                var rule = config.App(program.Process);
                for (int i = 0; i < choices.Count; i++)
                    AppendMenuW(states, rule?.State == choices[i] ? 8u : 0u, CmdState + i, Labels.Of(choices[i]).Replace("&", "&&"));
                AppendMenuW(states, 0x800, 0, null);
                AppendMenuW(states, rule?.EnglishPunctuation == true ? 8u : 0u, CmdPunctuation, Texts.Get("tray.punctuation"));
                AppendMenuW(states, rule?.HideIndicator == true ? 8u : 0u, CmdIndicator, Texts.Get("tray.hideIndicator"));
                AppendMenuW(states, 0x800, 0, null);
                AppendMenuW(states, rule is null ? 1u : 0u, CmdClear, Texts.Get("tray.clear"));
                attached = AppendMenuW(menu, 0x10, states, Texts.Get("tray.program", Labels.ProgramName(program.ProcessPath, program.Process).Replace("&", "&&")));
                AppendMenuW(menu, 0x800, 0, null);
            }
            AppendMenuW(menu, config.Enabled ? 8u : 0u, CmdToggle, Texts.Get("tray.enabled"));
            AppendMenuW(menu, 0, CmdOpen, Texts.Get("tray.open"));
            AppendMenuW(menu, 0x800, 0, null);
            AppendMenuW(menu, 0, CmdExit, Texts.Get("tray.exit"));

            GetCursorPos(out var point);
            SetForegroundWindow(Handle); // otherwise the menu does not close when clicking elsewhere
            int command = TrackPopupMenu(menu, 0x0100 | 0x0020 | 0x0002, point.X, point.Y, 0, Handle, 0);
            PostMessageW(Handle, 0, 0, 0);

            if (command == CmdOpen) Open();
            else if (command == CmdExit) Exit();
            else if (command == CmdToggle) Config.Update(c => c with { Enabled = !c.Enabled });
            else if (command == CmdPunctuation && program is not null)
                Config.SetAppPunctuation(program.Process, Labels.ProgramName(program.ProcessPath, program.Process),
                    Config.Current.App(program.Process)?.EnglishPunctuation != true);
            else if (command == CmdIndicator && program is not null)
                Config.SetAppIndicator(program.Process, Labels.ProgramName(program.ProcessPath, program.Process),
                    Config.Current.App(program.Process)?.HideIndicator != true);
            else if (command >= CmdClear && program is not null)
                Config.SetAppRule(program.Process, Labels.ProgramName(program.ProcessPath, program.Process),
                    command == CmdClear ? null : choices[command - CmdState]);
        }
        finally
        {
            if (states != 0 && !attached) DestroyMenu(states);
            DestroyMenu(menu);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize; public nint hWnd; public uint uID, uFlags, uCallbackMessage; public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATA data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadImageW(nint instance, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nint id, string? text);
    [DllImport("user32.dll")] private static extern bool ChangeWindowMessageFilterEx(nint hwnd, uint message, uint action, nint info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
}
