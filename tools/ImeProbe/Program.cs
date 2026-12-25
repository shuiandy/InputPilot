// End-to-end check: switch the state of test windows this tool opens, type "nihao ", and look at what arrives.
// It never types unless its own window is in front, and it waits for the user to be idle first.
using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;

if (InputPilot.Core.Terminal.ConsoleScreens.RunIfRequested(args)) return 0;
if (args is ["window"]) { EngineProbe.HostWindow(); return 0; }
if (args is ["restless"]) { EngineProbe.RestlessWindow(); return 0; }
var kinds = new Dictionary<string, ImeKind> { ["pinyin"] = ImeKind.MicrosoftPinyin, ["wetype"] = ImeKind.WeChat, ["sogou"] = ImeKind.Sogou, ["weasel"] = ImeKind.Weasel,
    ["baidu"] = ImeKind.Baidu, ["doubao"] = ImeKind.Doubao };
if (args.FirstOrDefault(kinds.ContainsKey) is { } named) // any part, with this one while another Chinese input method is turned on too
{
    args = [.. args.Where(a => a != named)];
    if (InputMethods.Choices(0x0804).FirstOrDefault(m => ChineseIme.Classify(m.Id.Clsid) == kinds[named]) is not { } method)
    { Console.WriteLine($"Turn on {named} next to another Chinese input method first."); return 2; }
    Probe.Chinese = InputStates.ForMethod(method.Id, InputState.Chinese);
    Probe.English = InputStates.ForMethod(method.Id, InputState.English);
}
bool features = args is ["features", _], terminalMode = args is ["terminal", _];
bool claudeMode = args is ["claude", _, ..]; // claude <a folder Claude Code already trusts> [ask]
bool coldMode = args is ["cold", ..], statesMode = args is ["states"], weChatMode = args is ["wechat", ..];
bool engineMode = args.Length > 0 && args[0] == "engine";
int cycles = !features && !terminalMode && !claudeMode && !coldMode && !statesMode && !weChatMode && args.Length > (engineMode ? 1 : 0) ? int.Parse(args[^1]) : 3;
string dir = Directory.CreateTempSubdirectory("inputpilot-probe").FullName;
Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.WriteLine($"Chinese IME: {ChineseIme.Current}, zh layout 0x{ImeController.FindLayout(true):X}, en layout 0x{ImeController.FindLayout(false):X}");

var waiting = Stopwatch.StartNew();
while (Native.IdleMilliseconds() < 15000)
{
    if (waiting.Elapsed.TotalMinutes > 5) { Console.WriteLine("SKIPPED: someone is using the computer."); return 2; }
    Thread.Sleep(500);
}

nint original = Native.GetForegroundWindow();
bool caps = Control.IsKeyLocked(Keys.CapsLock); // with it on every letter arrives as a capital, so turn it off meanwhile
if (caps) Probe.CapsLock();
var ime = new ImeController();
bool allOk = true;
try
{
    if (terminalMode) allOk = TerminalProbe.Run(dir, args[1]);
    else if (claudeMode) allOk = ClaudeProbe.Run(dir, args[1], args.Contains("ask"));
    else if (weChatMode) allOk = WeChatProbe.Run(dir);
    else if (coldMode) allOk = Cold();
    else if (statesMode) allOk = States();
    else if (features) allOk = FeatureProbe.Run(dir, args[1]);
    else if (engineMode) allOk = EngineProbe.Run(dir, cycles, args.Length > 2 ? args[1] : @"C:\Program Files\Google\Chrome\Application\chrome.exe");
    else
    {
        allOk &= WinForms();
        allOk &= Chrome();
        allOk &= Terminal();
    }
}
finally
{
    if (caps) Probe.CapsLock();
    Probe.Focus(original);
}
Console.WriteLine(allOk ? "ALL PASS" : "FAILURES");
return allOk ? 0 : 1;

bool WinForms()
{
    TextBox box = null!; Form form = null!; nint hwnd = 0;
    var ready = new ManualResetEventSlim();
    var ui = new Thread(() =>
    {
        form = new Form { Text = "InputPilot probe", Width = 500, Height = 200, StartPosition = FormStartPosition.CenterScreen };
        box = new TextBox { Dock = DockStyle.Fill, Multiline = true };
        form.Controls.Add(box);
        form.Shown += (_, _) => { hwnd = form.Handle; box.Focus(); ready.Set(); };
        Application.Run(form);
    });
    ui.SetApartmentState(ApartmentState.STA);
    ui.Start(); ready.Wait();
    bool ok = Run("Win32 text box", hwnd, () => form.Invoke(() => box.Text), () => form.Invoke(() => box.Clear()));
    form.Invoke(form.Close); ui.Join();
    return ok;
}

bool Chrome()
{
    string? exe = new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe", Probe.Edge }.FirstOrDefault(File.Exists);
    if (exe is null) { Console.WriteLine("Chrome: not installed"); return true; }
    string page = Path.Combine(dir, "probe.html");
    File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>IPP:</title><textarea id=t autofocus style='width:90%;height:80%'></textarea><script>t.oninput=()=>document.title='IPP:'+t.value;t.onkeydown=e=>{if(e.key=='F9'){t.value='';document.title='IPP:'}}</script>");
    using var process = Process.Start(new ProcessStartInfo(exe, $"--user-data-dir=\"{Path.Combine(dir, "chrome")}\" --no-first-run --no-default-browser-check --window-size=600,300 --app=\"file:///{page.Replace('\\', '/')}\"") { UseShellExecute = false })!;
    try
    {
        nint hwnd = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPP:"));
        if (hwnd == 0) { Console.WriteLine("Chrome: window not found"); return false; }
        Thread.Sleep(800);
        return Run("Chrome page", hwnd, () => Native.WindowText(hwnd)[4..], () => Probe.Key(0x78, hwnd));
    }
    finally { try { process.Kill(true); } catch { } }
}

bool Terminal()
{
    string output = Path.Combine(dir, "terminal.txt"), script = Path.Combine(dir, "read.ps1");
    File.WriteAllText(script, $"while($true){{ $x = Read-Host; if($x -eq 'q'){{break}}; [IO.File]::WriteAllText('{output}', $x) }}");
    Process.Start(new ProcessStartInfo("wt.exe", $"-w new --title InputPilotProbe --suppressApplicationTitle pwsh -NoProfile -File \"{script}\"") { UseShellExecute = true });
    nint hwnd = Probe.WaitWindow(h => Native.WindowText(h) == "InputPilotProbe");
    if (hwnd == 0) { Console.WriteLine("Terminal: window not found"); return false; }
    Thread.Sleep(1500);
    bool ok = Run("Windows Terminal", hwnd,
        () => { Probe.Key(0x0D, hwnd); Thread.Sleep(150); return File.Exists(output) ? File.ReadAllText(output) : ""; },
        () => File.Delete(output));
    if (ime.Apply(ImeController.FocusTarget(hwnd), InputState.EnglishKeyboard)) { Probe.Key('Q', hwnd); Probe.Key(0x0D, hwnd); }
    return ok;
}

// The first switch in a program that has just started, while its input method is still loading. Known: coming
// from WeChat Input, Microsoft Pinyin loses keys pressed at once; 30 ms later it does not.
bool Cold()
{
    bool ok = true;
    foreach (int wait in new[] { 0, 30, 60, 100 })
    {
        int wrong = 0; const int Rounds = 16; var notes = new List<string>();
        for (int i = 0; i < Rounds; i++)
        {
            using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:") && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == host.Id);
                if (!Probe.Focus(w)) { notes.Add("no focus"); wrong++; continue; }
                nint target = ImeController.FocusTarget(w);
                // Come from the other input method when there is one, else from the English keyboard.
                var other = InputMethods.Choices(0x0804).FirstOrDefault(m => m.Id != Probe.Chinese.Method());
                ime.Apply(target, i % 2 == 0 && other is not null ? InputStates.ForMethod(other.Id, InputState.Chinese) : InputState.EnglishKeyboard);
                var clock = Stopwatch.StartNew();
                bool applied = ime.Apply(target, Probe.Chinese);
                long took = clock.ElapsedMilliseconds;
                Thread.Sleep(wait);
                foreach (char c in "NIHAO ") Probe.Key(c, w);
                Thread.Sleep(300);
                string text = Native.WindowText(w)[4..];
                if (!applied || text != "你好") { wrong++; notes.Add($"#{i} '{text}' applied={applied} {took}ms"); }
            }
            finally { try { host.Kill(); } catch { } }
        }
        Console.WriteLine($"first switch, typing after {wait} ms: {wrong}/{Rounds} wrong {string.Join(" | ", notes)}");
        ok &= wrong == 0;
    }
    return ok;
}

// Every way into each state: from the other mode, from the English keyboard, and after the user pressed Shift.
bool States()
{
    using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
    try
    {
        nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:") && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == host.Id);
        Thread.Sleep(800);
        if (!Probe.Focus(w)) { Console.WriteLine("no focus"); return false; }
        nint target = ImeController.FocusTarget(w);
        bool TypesChinese()
        {
            Probe.Key(0x1B, w); Probe.Key(0x78, w); Thread.Sleep(100);
            foreach (char c in "NIHAO ") Probe.Key(c, w);
            Thread.Sleep(300);
            return Native.WindowText(w)[4..].Any(c => c is >= '\u4E00' and <= '\u9FFF');
        }
        ime.Apply(target, Probe.Chinese); Thread.Sleep(1200);
        bool ok = true;
        foreach (string way in new[] { "", "Shift", "keyboard", "by hand", "Shift, keyboard" })
            foreach (var from in new[] { Probe.Chinese, Probe.English })
                foreach (var wanted in new[] { Probe.Chinese, Probe.English })
                {
                    int wrong = 0, misread = 0; const int Rounds = 5;
                    for (int i = 0; i < Rounds; i++)
                    {
                        ime.Apply(target, from); Thread.Sleep(100);
                        if (way.StartsWith("Shift")) { Probe.Tap(0xA0, w); Thread.Sleep(300); }
                        if (way.EndsWith("keyboard") || way == "by hand") { ime.Apply(target, InputState.EnglishKeyboard); Thread.Sleep(200); }
                        if (way == "by hand") // the user picks the Chinese keyboard, the engine only watches
                        {
                            ime.Settle(target);
                            Native.PostMessageW(target, Native.WM_INPUTLANGCHANGEREQUEST, 0, ImeController.FindLayout(true)); Thread.Sleep(300);
                            ime.Settle(target);
                            if ((ime.Read(target).State.General() == InputState.Chinese) != TypesChinese()) misread++;
                        }
                        bool applied = ime.Apply(target, wanted); Thread.Sleep(100);
                        if (!applied || TypesChinese() != (wanted == Probe.Chinese)) wrong++;
                        if ((ime.Read(target).State.General() == InputState.Chinese) != (wanted == Probe.Chinese)) misread++;
                    }
                    ok &= wrong + misread == 0;
                    Console.WriteLine($"  {(wrong + misread == 0 ? "ok  " : "FAIL")} {from.General()}{(way == "" ? "" : ", " + way)} to {wanted.General()}: {wrong} wrong, {misread} misread of {Rounds}");
                }
        ime.Apply(target, Probe.Chinese);
        return ok;
    }
    finally { try { host.Kill(); } catch { } }
}

bool Run(string name, nint hwnd, Func<string> read, Action clear)
{
    InputState[] sequence = [Probe.Chinese, Probe.English, InputState.EnglishKeyboard, Probe.English, Probe.Chinese, InputState.EnglishKeyboard];
    int pass = 0, total = 0; var times = new List<long>();
    for (int i = 0; i < cycles; i++)
        foreach (var wanted in sequence)
        {
            if (!Probe.Focus(hwnd)) { Console.WriteLine($"{name}: could not get focus"); return false; }
            clear();
            nint target = ImeController.FocusTarget(hwnd);
            var clock = Stopwatch.StartNew();
            bool applied = ime.Apply(target, wanted);
            times.Add(clock.ElapsedMilliseconds);
            foreach (char c in "NIHAO ") Probe.Key(c, hwnd);
            Thread.Sleep(200 + Probe.Extra);
            string text = read().Trim();
            bool typedChinese = text.Any(c => c >= 0x4E00 && c <= 0x9FFF);
            bool good = applied && text.Length > 0 && typedChinese == (wanted == Probe.Chinese);
            total++; if (good) pass++;
            else Console.WriteLine($"  {name} #{i} {wanted}: applied={applied} text='{text}' now={ime.Read(target)}");
        }
    var caret = CaretLocator.Find(ImeController.FocusTarget(hwnd));
    Console.WriteLine($"{name}: caret {(caret is { } c0 ? c0.ToString() : "not exposed")}");
    times.Sort();
    Console.WriteLine($"{name}: {pass}/{total} passed, switch median {times[times.Count / 2]}ms, max {times[^1]}ms");
    return pass == total;
}

static class Probe
{
    public const string Edge = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
    /// <summary>More patience before reading a result, for a slow machine such as Windows Sandbox: IMEPROBE_WAIT in ms.</summary>
    public static readonly int Extra = int.TryParse(Environment.GetEnvironmentVariable("IMEPROBE_WAIT"), out int ms) ? ms : 0;

    /// <summary>What the checks ask for: any Chinese input method, or a certain one.</summary>
    public static InputState Chinese = InputState.Chinese, English = InputState.English;

    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public nint extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public nint extra; }
    [StructLayout(LayoutKind.Explicit)] struct Union { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public Union u; }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint type);

    public static void CapsLock()
    {
        var down = new INPUT { type = 1 }; down.u.ki = new KEYBDINPUT { vk = 0x14, scan = 0x3A };
        var up = down; up.u.ki.flags = 2;
        SendInput(2, [down, up], Marshal.SizeOf<INPUT>());
        Thread.Sleep(200);
    }

    public static void Key(int vk, nint expected, int pause = 25)
    {
        if (Native.GetForegroundWindow() != expected) throw new InvalidOperationException("Focus moved away; stopped typing.");
        ushort scan = (ushort)MapVirtualKeyW((uint)vk, 0);
        var down = new INPUT { type = 1 }; down.u.ki = new KEYBDINPUT { vk = (ushort)vk, scan = scan };
        var up = down; up.u.ki.flags = 2;
        SendInput(2, [down, up], Marshal.SizeOf<INPUT>());
        if (pause > 0) Thread.Sleep(pause);
    }

    public static void Chord(int modifier, int vk, nint expected) => Chord([modifier], vk, expected);

    public static void Chord(int[] modifiers, int vk, nint expected, Action? beforeRelease = null)
    {
        void Send(int m, uint flags)
        {
            var input = new INPUT { type = 1 };
            input.u.ki = new KEYBDINPUT { vk = (ushort)m, scan = (ushort)MapVirtualKeyW((uint)m, 0), flags = flags };
            SendInput(1, [input], Marshal.SizeOf<INPUT>());
            Thread.Sleep(10);
        }
        foreach (int m in modifiers) Send(m, 0);
        try { Key(vk, expected); beforeRelease?.Invoke(); } finally { foreach (int m in modifiers.Reverse()) Send(m, 2); }
    }

    /// <summary>Presses and releases one key, telling left and right modifiers apart.</summary>
    public static void Tap(int vk, nint expected, int hold = 40)
    {
        if (Native.GetForegroundWindow() != expected) throw new InvalidOperationException("Focus moved away; stopped typing.");
        uint extended = vk is 0xA3 or 0xA5 ? 1u : 0;
        foreach (uint flags in (uint[])[extended, extended | 2])
        {
            var input = new INPUT { type = 1 };
            input.u.ki = new KEYBDINPUT { vk = (ushort)vk, scan = (ushort)MapVirtualKeyW((uint)vk, 0), flags = flags };
            SendInput(1, [input], Marshal.SizeOf<INPUT>());
            Thread.Sleep(hold);
        }
    }

    public static bool Focus(nint hwnd)
    {
        for (int i = 0; i < 20; i++)
        {
            if (Native.GetForegroundWindow() == hwnd) return true;
            // An empty mouse event makes this process the last input source, which Windows requires for focus changes.
            SendInput(1, [new INPUT { type = 0 }], Marshal.SizeOf<INPUT>());
            Native.SetForegroundWindow(hwnd);
            Thread.Sleep(50);
        }
        return false;
    }

    public static nint WaitWindow(Func<nint, bool> match)
    {
        for (int i = 0; i < 80; i++)
        {
            nint found = 0;
            Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && match(h)) { found = h; return false; } return true; }, 0);
            if (found != 0) return found;
            Thread.Sleep(100);
        }
        return 0;
    }
}
