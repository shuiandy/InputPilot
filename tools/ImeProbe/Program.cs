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
foreach (var (name, language) in new[] { ("japanese", 0x0411), ("korean", 0x0412) }) // the switching checks and states, with this language in place of Chinese
    if (args.Contains(name))
    {
        args = [.. args.Where(a => a != name)];
        if (ImeController.Layouts().All(l => (l & 0xFFFF) != language)) { Console.WriteLine($"Add {name} in Windows first."); return 2; }
        Probe.Language = language;
        Probe.Chinese = InputStates.ForLanguage(language, InputState.Chinese);
        Probe.English = InputStates.ForLanguage(language, InputState.English);
    }
bool features = args is ["features", _], terminalMode = args is ["terminal", _];
bool claudeMode = args is ["claude", _, ..]; // claude <a folder Claude Code already trusts> [ask]
bool coldMode = args is ["cold", ..], statesMode = args is ["states"], modesMode = args is ["modes", ..], keepMode = args is ["keep"], leaveMode = args is ["leave"], weChatMode = args is ["wechat", ..];
bool engineMode = args.Length > 0 && args[0] == "engine";
int cycles = !features && !terminalMode && !claudeMode && !coldMode && !statesMode && !modesMode && !keepMode && !leaveMode && !weChatMode && args.Length > (engineMode ? 1 : 0) ? int.Parse(args[^1]) : 3;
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
    else if (modesMode) allOk = Modes();
    else if (keepMode) allOk = Keep();
    else if (leaveMode) allOk = Leave();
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
    File.WriteAllText(script, $"while($true){{ $x = Read-Host; if($x -eq 'q'){{break}}; if($x){{[IO.File]::WriteAllText('{output}', $x)}} }}");
    try { Process.Start(new ProcessStartInfo("wt.exe", $"-w new --title InputPilotProbe --suppressApplicationTitle pwsh -NoProfile -File \"{script}\"") { UseShellExecute = true }); }
    catch (System.ComponentModel.Win32Exception) { Console.WriteLine("Terminal: not installed"); return true; }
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

// What the input method reports and types after its own keys and after each value written from outside. Shows, does not judge.
bool Modes()
{
    using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
    try
    {
        nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:") && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == host.Id);
        Thread.Sleep(800);
        if (!Probe.Focus(w)) { Console.WriteLine("no focus"); return false; }
        nint target = ImeController.FocusTarget(w), imeWindow = Native.ImmGetDefaultIMEWnd(target);
        void Write(int command, int value) => Native.SendMessageTimeoutW(imeWindow, Native.WM_IME_CONTROL, command, value, Native.SMTO_ABORTIFHUNG, 500, out _);
        void Show(string what)
        {
            Thread.Sleep(200);
            var before = ime.Read(target);
            Probe.Key(0x1B, w); Probe.Key(0x78, w); Thread.Sleep(100);
            Probe.Word(w); Thread.Sleep(300);
            string typed = Native.WindowText(w)[4..].Trim();
            Probe.Key(0x78, w); Thread.Sleep(100); // a second word, in case only the first one is off
            Probe.Word(w); Thread.Sleep(300);
            var after = ime.Read(target);
            Console.WriteLine($"  {what}: open {before.Open}, conversion 0x{before.Conversion:X}, read as {before.State.Mode()}, typed '{typed}' and '{Native.WindowText(w)[4..].Trim()}', then open {after.Open}, conversion 0x{after.Conversion:X}");
        }
        // modes o0,o1,c1B,c19 ...: only these steps. o open status, c conversion mode, k mode key, t any key, g Alt + `, w wait in ms, e English keyboard, b back from it, a the switch InputPilot makes.
        if (args.Length > 1)
        {
            ime.Apply(target, Probe.Chinese.AnyMode());
            foreach (string steps in args[1..])
            {
                foreach (string step in steps.Split(','))
                {
                    int value = step.Length > 1 ? Convert.ToInt32(step[1..], step[0] == 'w' ? 10 : 16) : 0;
                    switch (step[0])
                    {
                        case 'o': Write(Native.IMC_SETOPENSTATUS, value); break;
                        case 'c': Write(Native.IMC_SETCONVERSIONMODE, value); break;
                        case 'k': Probe.Tap(Probe.ModeKey, w); Thread.Sleep(200); break;
                        case 't': Probe.Tap(value, w); Thread.Sleep(200); break;
                        case 'g': Probe.Chord(0x12, 0xC0, w); Thread.Sleep(200); break;
                        case 'w': Thread.Sleep(value); break;
                        case 'e' or 'b': Native.PostMessageW(target, Native.WM_INPUTLANGCHANGEREQUEST, 0, step[0] == 'e' ? ImeController.FindLayout(chinese: false)
                            : ImeController.Layouts().First(l => Probe.Language == 0 ? (l & 0x3FF) == 0x04 : (l & 0xFFFF) == Probe.Language)); Thread.Sleep(400); break;
                        case 'a': ime.Apply(target, value == 0 ? Probe.English : Probe.Chinese); break;
                    }
                }
                Show(steps);
            }
            return true;
        }
        ime.Apply(target, Probe.Chinese.AnyMode()); Show("as found");
        for (int i = 1; i <= 4; i++) { Probe.Tap(Probe.ModeKey, w); Show($"mode key, time {i}"); }
        for (int i = 0; i < 4; i++) { Write(Native.IMC_SETOPENSTATUS, i % 2); Show($"wrote open {i % 2}"); }
        foreach (int wait in new[] { 0, 1500 })
        {
            Write(Native.IMC_SETOPENSTATUS, 0); Thread.Sleep(200); Write(Native.IMC_SETOPENSTATUS, 1); Thread.Sleep(wait); Show($"closed, opened, waited {wait} ms");
            Write(Native.IMC_SETOPENSTATUS, 0); Thread.Sleep(200); Write(Native.IMC_SETOPENSTATUS, 1); Thread.Sleep(wait);
            Write(Native.IMC_SETCONVERSIONMODE, ime.Read(target).Conversion ?? 0); Show($"closed, opened, waited {wait} ms, wrote the same conversion again");
        }
        foreach (int open in new[] { 1, 0 })
            foreach (int mode in new[] { 0x00, 0x01, 0x10, 0x18, 0x19, 0x1B, 0x13, 0x09 })
            {
                Write(Native.IMC_SETOPENSTATUS, open); Write(Native.IMC_SETCONVERSIONMODE, mode);
                Show($"wrote open {open}, conversion 0x{mode:X2}");
            }
        ime.Apply(target, Probe.Chinese); Show("switched to its own script");
        return true;
    }
    finally { try { host.Kill(); } catch { } }
}

// Whether a mode outlasts the English keyboard and a visit to another window, when nothing sets it again. Shows, does not judge.
bool Keep()
{
    using var first = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
    using var second = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
    try
    {
        nint Window(Process p) => Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:") && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == p.Id);
        nint a = Window(first), b = Window(second);
        Thread.Sleep(800);
        nint own = ImeController.Layouts().First(l => Probe.Language == 0 ? (l & 0x3FF) == 0x04 : (l & 0xFFFF) == Probe.Language), english = ImeController.FindLayout(chinese: false);
        void Layout(nint w, nint layout) { Native.PostMessageW(ImeController.FocusTarget(w), Native.WM_INPUTLANGCHANGEREQUEST, 0, layout); Thread.Sleep(400); }
        string Look(nint w)
        {
            var read = ime.Read(ImeController.FocusTarget(w));
            Probe.Key(0x1B, w); Probe.Key(0x78, w); Thread.Sleep(100);
            Probe.Word(w); Thread.Sleep(300 + Probe.Extra);
            string text = Native.WindowText(w)[4..].Trim();
            return $"{(Probe.OwnScript(text) ? "native" : "english")} '{text}' (read as {read.State.Mode()}, open {read.Open}, 0x{read.Conversion:X})";
        }
        foreach (string way in new[] { "English keyboard and back", "other window and back", "other window, seen there" })
            foreach (var mode in new[] { Probe.Chinese, Probe.English })
                for (int i = 0; i < 3; i++)
                {
                    // The other window starts in the opposite mode, so that a shared mode shows.
                    if (!Probe.Focus(b)) { Console.WriteLine("no focus"); return false; }
                    ime.Apply(ImeController.FocusTarget(b), mode == Probe.Chinese ? Probe.English : Probe.Chinese); Thread.Sleep(200);
                    if (!Probe.Focus(a)) { Console.WriteLine("no focus"); return false; }
                    bool applied = ime.Apply(ImeController.FocusTarget(a), mode); Thread.Sleep(200);
                    if (way.StartsWith("English")) { Layout(a, english); Layout(a, own); }
                    else { Probe.Focus(b); Thread.Sleep(400); if (way.EndsWith("back")) { Probe.Focus(a); Thread.Sleep(400); } }
                    Console.WriteLine($"  {mode.Mode()}, {way} #{i}: applied {applied}, {Look(way.EndsWith("there") ? b : a)}");
                }
        return true;
    }
    finally { try { first.Kill(); second.Kill(); } catch { } }
}

// Typing right after the switch from the input method's own script to the English keyboard.
bool Leave()
{
    using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
    try
    {
        nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:") && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == host.Id);
        Thread.Sleep(800);
        if (!Probe.Focus(w)) { Console.WriteLine("no focus"); return false; }
        nint target = ImeController.FocusTarget(w);
        bool ok = true;
        foreach (bool typed in new[] { false, true }) // whether something was typed in its own script before
            foreach (int wait in new[] { 0, 20, 50, 100, 200 })
            {
                var wrong = new List<string>(); const int Rounds = 8;
                for (int i = 0; i < Rounds; i++)
                {
                    ime.Apply(target, Probe.Chinese); Thread.Sleep(150);
                    if (typed) { Probe.Word(w); Thread.Sleep(200); }
                    Probe.Key(0x78, w); Thread.Sleep(80);
                    bool applied = ime.Apply(target, InputState.EnglishKeyboard);
                    Thread.Sleep(wait);
                    Probe.Word(w); Thread.Sleep(200 + Probe.Extra);
                    string text = Native.WindowText(w)[4..].Trim();
                    if (!applied || text != "nihao") wrong.Add(text);
                }
                ok &= wrong.Count == 0;
                Console.WriteLine($"  {(typed ? "after typing" : "without typing")}, {wait} ms after the switch: {wrong.Count}/{Rounds} wrong {string.Join(" | ", wrong.Distinct())}");
            }
        return ok;
    }
    finally { try { host.Kill(); } catch { } }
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
            Probe.Word(w);
            Thread.Sleep(300);
            return Probe.OwnScript(Native.WindowText(w)[4..]);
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
                        if (way.StartsWith("Shift")) { Probe.Tap(Probe.ModeKey, w); Thread.Sleep(300); }
                        if (way.EndsWith("keyboard") || way == "by hand") { ime.Apply(target, InputState.EnglishKeyboard); Thread.Sleep(200); }
                        if (way == "by hand") // the user picks the Chinese keyboard, the engine only watches
                        {
                            ime.Settle(target);
                            Native.PostMessageW(target, Native.WM_INPUTLANGCHANGEREQUEST, 0, ImeController.Layouts().First(l => Probe.Language == 0 ? (l & 0x3FF) == 0x04 : (l & 0xFFFF) == Probe.Language)); Thread.Sleep(300);
                            ime.Settle(target);
                            if ((ime.Read(target).State.Mode() == InputState.Chinese) != TypesChinese()) misread++;
                        }
                        bool applied = ime.Apply(target, wanted); Thread.Sleep(100);
                        if (!applied || TypesChinese() != (wanted == Probe.Chinese)) wrong++;
                        if ((ime.Read(target).State.Mode() == InputState.Chinese) != (wanted == Probe.Chinese)) misread++;
                    }
                    ok &= wrong + misread == 0;
                    Console.WriteLine($"  {(wrong + misread == 0 ? "ok  " : "FAIL")} {from.Mode()}{(way == "" ? "" : ", " + way)} to {wanted.Mode()}: {wrong} wrong, {misread} misread of {Rounds}");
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
            Probe.Word(hwnd);
            Thread.Sleep(200 + Probe.Extra);
            string text = read().Trim();
            bool typedChinese = Probe.OwnScript(text);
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

    /// <summary>Set while another language takes the place of Chinese.</summary>
    public static int Language;

    /// <summary>What the user presses to change the mode: Shift, the half-width/full-width key or the Hangul key.</summary>
    public static int ModeKey => Language switch { 0x0411 => 0x19, 0x0412 => 0x15, _ => 0xA0 };

    /// <summary>A word that every input method turns into its own script. Japanese needs Enter to accept it.</summary>
    public static void Word(nint expected)
    {
        foreach (char c in "NIHAO ") Key(c, expected);
        if (Language == 0x0411) Key(0x0D, expected);
    }

    public static bool OwnScript(string text) => text.Any(c => c is >= '\u3040' and <= '\u30FF' or >= '\u3130' and <= '\u318F' or >= '\u4E00' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7A3');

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
