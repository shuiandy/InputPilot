using System.Diagnostics;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Input;
using InputPilot.Core.Interop;

/// <summary>Types punctuation and presses shortcuts in real windows while the real engine runs.</summary>
static class FeatureProbe
{
    public static bool Run(string dir, string part)
    {
        var store = new ConfigStore(Path.Combine(dir, "config"));
        foreach (string p in new[] { "ImeProbe.exe", "chrome.exe", "msedge.exe", "firefox.exe", "WindowsTerminal.exe" })
        {
            store.SetAppRule(p, p, Probe.Chinese);
            store.SetAppPunctuation(p, p, true);
        }
        store.SetShortcut(ShortcutAction.Chinese, "Ctrl+Shift+F9");
        store.SetShortcut(ShortcutAction.English, "Ctrl+Shift+F10");
        store.SetShortcut(ShortcutAction.EnglishKeyboard, "Ctrl+Alt+F11");
        store.SetShortcut(ShortcutAction.ToggleEnabled, "Alt+Shift+F12");

        int pass = 0, total = 0;
        EngineStatus? status = null;
        ShortcutAction? pressed = null;
        using var engine = new SwitchEngine(store);
        engine.StatusChanged += s => status = s;
        engine.Failed += e => Console.WriteLine("engine error: " + e);
        using var hotkeys = new HotkeyListener(store, e => Console.WriteLine("hotkey error: " + e));
        hotkeys.Pressed += (a, since, target) => { pressed = a; engine.Run(a, since, target); };
        engine.Start();

        if (part == "win32") using (var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!)
        {
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:")
                    && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == host.Id);
                Thread.Sleep(500);
                string Read() => Native.WindowText(w)[4..];
                void Clear() { Probe.Key(0x1B, w); Probe.Key(0x78, w); }
                Punctuation("Win32", w, Read, Clear);
                Expect("partial highlight keeps text", w, Read, Clear, "NIHAO>,", t => t.Length > 1 && !t.Any(char.IsAsciiLetter));
                // Some input methods show a message in their candidate window for a second after a switch.
                Clear();
                Probe.Tap(0xA0, w); Thread.Sleep(400); Probe.Tap(0xA0, w); Thread.Sleep(450);
                Probe.Key(Vk(','), w); Thread.Sleep(300);
                Check($"comma right after Shift, Shift -> '{Read()}'", Read() == ",");
                Expect("capital first", w, Read, Clear, "^N,", t => t.EndsWith(','));

                foreach (var (mods, key, want) in new[] { (new[] { 0x11, 0x10 }, 0x79, InputState.English), ([0x11, 0x10], 0x78, InputState.Chinese), ([0x11, 0x12], 0x7A, InputState.EnglishKeyboard), ([0x11, 0x10], 0x78, InputState.Chinese), ([0x11, 0x10], 0x79, InputState.English) })
                {
                    Clear(); pressed = null;
                    Probe.Chord(mods, key, w);
                    Thread.Sleep(700);
                    foreach (char c in "NIHAO ,") Send(c, w);
                    Thread.Sleep(250);
                    string text = Read();
                    Check($"shortcut to {want}: pressed {pressed}, typed '{text}'", pressed == (ShortcutAction)(int)want && text.Any(Han) == (want == InputState.Chinese) && text.EndsWith(','));
                }
                pressed = null; Probe.Chord([0x12, 0x10], 0x7B, w); Thread.Sleep(200);
                Check("shortcut to pause", pressed == ShortcutAction.ToggleEnabled);

                store.SetAppPunctuation("ImeProbe.exe", "", false);
                Thread.Sleep(500);
                Check("changing punctuation keeps manual English", status?.State.General() == InputState.English);
                engine.Run(ShortcutAction.Chinese, Environment.TickCount64);
                Thread.Sleep(700);
                Expect("switched off gives Chinese punctuation", w, Read, Clear, "NIHAO,", t => t == "你好，");
                store.Update(c => c with { RestoreManual = true });
                store.SetAppRule("ImeProbe.exe", "Probe", Probe.English);
                Thread.Sleep(700);
                Check("edited rule takes priority", status?.State == Probe.English);
                engine.Run(ShortcutAction.Chinese, Environment.TickCount64);
                Thread.Sleep(700);
                store.Update(c => c with { IndicatorSize = IndicatorSize.Large });
                Thread.Sleep(600);
                Check("appearance change keeps manual Chinese", status?.State == Probe.Chinese);
                var installed = InputMethods.Enabled().Where(m => m.Id.Language == 0x0804).ToList();
                if (installed.Count == 1)
                {
                    var ime = new ImeController();
                    foreach (var mode in new[] { InputState.English, InputState.Chinese })
                    {
                        var specific = InputStates.ForMethod(installed[0].Id, mode);
                        bool applied = ime.Apply(ImeController.FocusTarget(w), specific, origin: InputTarget.Current);
                        Thread.Sleep(500);
                        Clear();
                        foreach (char c in "NIHAO ") Send(c, w);
                        Thread.Sleep(300);
                        string text = Read();
                        Check($"saved specific method with only one installed: {mode}, typed '{text}'",
                            applied && text.Length > 0 && text.Any(Han) == (mode == InputState.Chinese));
                    }
                }
                store.SetAppRule("ImeProbe.exe", "Probe", Probe.Chinese);
                store.SetAppPunctuation("ImeProbe.exe", "", true);
                Thread.Sleep(700);
                FocusChanges(w, Clear);
            }
            finally { try { host.Kill(); } catch { } }
        }
        if (part == "taps") Taps();
        if (part == "methods") Methods();
        if (part == "fast") Fast();
        if (part == "focus") Focus();
        if (part == "chrome") Chrome();
        if (part == "chromefast") Chrome(true);
        if (part == "firefox") Firefox();
        if (part == "terminal") Terminal();
        Console.WriteLine($"Features: {pass}/{total} passed");
        return pass == total;

        void FocusChanges(nint first, Action clear)
        {
            using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
            try
            {
                nint second = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:")
                    && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == other.Id);
                if (second == 0) throw new InvalidOperationException("Second test window did not open.");
                // Compare immediate focus loss with the same sequence while the filter is off.
                // An interrupted IME composition may leave raw letters in the original edit box.
                for (int i = 0; i < 15; i++)
                {
                    bool baseline = i >= 10;
                    if (i == 10) store.SetAppPunctuation("ImeProbe.exe", "", false);
                    if (!Probe.Focus(first)) throw new InvalidOperationException("Test window lost focus.");
                    Thread.Sleep(500);
                    clear();
                    Thread.Sleep(100);
                    bool immediate = baseline || i % 2 == 0;
                    foreach (char c in "NIHAO") Probe.Key(Vk(c), first, immediate ? 0 : 25);
                    Probe.Key(Vk(','), first, 0);
                    Probe.Key('X', first, 0);
                    // On alternate runs, try to switch after composition but before the delayed punctuation.
                    var start = Stopwatch.StartNew();
                    while (!immediate && Native.WindowText(first) == "IPW:" && start.ElapsedMilliseconds < 20) Thread.Sleep(1);
                    long delay = start.ElapsedMilliseconds;
                    if (!Probe.Focus(second)) throw new InvalidOperationException("Could not switch to second test window.");
                    Thread.Sleep(500);
                    string a = Native.WindowText(first), b = Native.WindowText(second);
                    Check($"no delayed input in second window {i + 1} (filter {!baseline}, {delay}ms, first '{a}', second '{b}')",
                        a.StartsWith("IPW:") && b == "IPW:" && (immediate || a.Skip(4).Any(Han)));
                }
                engine.Run(ShortcutAction.English, Environment.TickCount64, new InputTarget(first, first));
                Thread.Sleep(600);
                Check("expired shortcut target ignored", status?.Context.Window == second && status.State == Probe.Chinese);
                if (!Probe.Focus(first)) throw new InvalidOperationException("Test window lost focus.");
                Thread.Sleep(600);
                pressed = null;
                Probe.Chord([0x11, 0x10], 0x79, first, () =>
                {
                    if (!SpinWait.SpinUntil(() => pressed == ShortcutAction.English, 400) || !Probe.Focus(second))
                        throw new InvalidOperationException("Could not move focus during the shortcut.");
                });
                Thread.Sleep(700);
                Check("switching windows while modifiers are held cancels the shortcut",
                    status?.Context.Window == second && status.State == Probe.Chinese);
            }
            finally { if (!other.HasExited) other.Kill(); }
        }

        // The indicator must also show up when the focus moves on while the engine is still dealing with the new window.
        void Focus()
        {
            using var plain = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
            using var restless = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "restless") { UseShellExecute = false })!;
            try
            {
                nint Window(Process p) => Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IP")
                    && Native.GetWindowThreadProcessId(h, out uint pid) != 0 && pid == p.Id);
                nint a = Window(plain), b = Window(restless), announced = 0;
                if (a == 0 || b == 0) { Check("test windows opened", false); return; }
                engine.StatusChanged += s => { if (s.Announce) Volatile.Write(ref announced, s.Context.Window); };
                int missed = 0; const int Rounds = 120;
                for (int i = 0; i < Rounds; i++)
                {
                    if (!Probe.Focus(a)) throw new InvalidOperationException("Test window lost focus.");
                    Thread.Sleep(200);
                    if (!Probe.Focus(b)) throw new InvalidOperationException("Test window lost focus.");
                    if (!SpinWait.SpinUntil(() => Volatile.Read(ref announced) == b, 700)) missed++;
                }
                Check($"indicator announced while the focus moves on, {Rounds} times, missed: {missed}", missed == 0);
            }
            finally { foreach (var p in new[] { plain, restless }) try { p.Kill(); } catch { } }
        }

        // How often does fast typing end up in the wrong order? One lucky run proves nothing.
        void Fast()
        {
            using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:"));
                Thread.Sleep(500); Probe.Focus(w); Thread.Sleep(1200);
                foreach (int pause in new[] { 0, 8 })
                {
                    var wrong = new List<string>();
                    for (int i = 0; i < 30; i++)
                    {
                        Probe.Key(0x1B, w); Probe.Key(0x78, w); Thread.Sleep(150);
                        foreach (char c in "NIHAO,NIHAO") Probe.Key(Vk(c), w, pause);
                        Probe.Chord([0x10], 0xBF, w);
                        foreach (char c in "NIHAO.") Probe.Key(Vk(c), w, pause);
                        Thread.Sleep(900);
                        string text = Native.WindowText(w)[4..];
                        if (text != "你好,你好?你好.") wrong.Add(text);
                    }
                    Check($"30 times with {pause} ms between keys, wrong: {wrong.Count} {string.Join(" | ", wrong)}", wrong.Count == 0);
                }
            }
            finally { try { host.Kill(); } catch { } }
        }

        void Punctuation(string name, nint w, Func<string> read, Action clear)
        {
            Probe.Focus(w);
            for (int i = 0; i < 200 && !(status?.Context.Window == w && status.State.General() == InputState.Chinese); i++) Thread.Sleep(10);
            Thread.Sleep(300);
            foreach (var (keys, want) in new[]
            {
                ("NIHAO,", "你好,"), ("NIHAO ,", "你好,"), ("NIHAO~,", "你好,"), ("NIHAO ~.", "你好."), (",.;", ",.;"), ("NIHAO^/", "你好?"),
                ("NIHAO^1^-", "你好!_"), ("^9NIHAO^0", "(你好)"), ("^'NIHAO^'", "\"你好\""), ("^;[]\\", ":[]\\"), ("XI'AN,", "西安,"),
                ("^'NIHAO^'NIHAO,NIHAO.", "\"你好\"你好,你好."), ("!NIHAO,NIHAO^/NIHAO.", "你好,你好?你好."), ("!^'NIHAO^'NIHAO,,", "\"你好\"你好,,"),
                ("NIHAOSHIJIE~2~,", null!), ("WOMENJINTIANYIQIQUCHIFAN,", null!),
            })
                Expect($"{name} {keys}", w, read, clear, keys, t => want is null ? t.EndsWith(',') && !t.Any(char.IsAsciiLetter) && t.Any(Han) : t == want);
        }

        void Expect(string name, nint w, Func<string> read, Action clear, string keys, Func<string, bool> good)
        {
            if (Native.GetForegroundWindow() != w) Probe.Focus(w);
            clear(); Thread.Sleep(200);
            // "!" types with no pause between keys, faster than anyone can.
            int pause = keys[0] == '!' ? 0 : 25;
            for (int i = pause == 0 ? 1 : 0; i < keys.Length; i++)
            {
                if (keys[i] == '~') Thread.Sleep(350);
                else if (keys[i] == '>') Probe.Key(0x27, w);
                else if (keys[i] == '^') Probe.Chord([0x10], Vk(keys[++i]), w);
                else Probe.Key(Vk(keys[i]), w, pause);
            }
            Thread.Sleep((pause == 0 ? 600 : 250) + Probe.Extra);
            string text = read();
            Check($"{name} -> '{text}' (state {status?.State})", good(text) && status?.State.General() == InputState.Chinese);
            if (status?.State.General() != InputState.Chinese) new ImeController().Apply(ImeController.FocusTarget(w), Probe.Chinese);
        }

        void Taps()
        {
            const int LShift = 0xA0, RCtrl = 0xA3, LAlt = 0xA4;
            bool? caps = null;
            engine.CapsLockChanged += on => caps = on;
            using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:"));
                Thread.Sleep(500);
                Probe.Focus(w);
                void Set(params (ShortcutAction Action, string Keys)[] shortcuts)
                {
                    store.Update(c => c with { Shortcuts = [.. shortcuts.Select(s => new InputPilot.Core.Config.Shortcut(s.Action, s.Keys))] });
                    Thread.Sleep(700);
                }
                void Expect(string name, InputState want, Action act)
                {
                    pressed = null;
                    act();
                    Thread.Sleep(900); // long enough for the IME's own reaction to show
                    Probe.Key(0x1B, w); Probe.Key(0x78, w);
                    foreach (char c in "NIHAO ") Send(c, w);
                    Thread.Sleep(250);
                    string text = Native.WindowText(w)[4..];
                    Check($"{name}: {status?.State}, typed '{text}'", status?.State.General() == want && text.Length > 0 && text.Any(Han) == (want == InputState.Chinese));
                }

                Set((ShortcutAction.Cycle, "RCtrl"), (ShortcutAction.EnglishKeyboard, "LShift x2"));
                Expect("start", InputState.Chinese, () => { });
                Expect("RCtrl cycles", InputState.English, () => Probe.Tap(RCtrl, w));
                Expect("RCtrl cycles back", InputState.Chinese, () => Probe.Tap(RCtrl, w));
                Expect("two quick taps cycle twice", InputState.Chinese, () => { Probe.Tap(RCtrl, w); Probe.Tap(RCtrl, w); });
                Expect("a held key does nothing", InputState.Chinese, () => Probe.Tap(RCtrl, w, 500));
                Check("no action for a held key", pressed is null);
                Expect("a combination does nothing", InputState.Chinese, () => Probe.Chord([RCtrl], 0x77, w));
                Check("no action for a combination", pressed is null);
                Expect("double Shift", InputState.EnglishKeyboard, () => { Probe.Tap(LShift, w); Probe.Tap(LShift, w); });
                Expect("cycle from a state outside it", InputState.Chinese, () => Probe.Tap(RCtrl, w));

                Set((ShortcutAction.Cycle, "LShift"));
                for (int i = 0; i < 4; i++)
                    Expect($"Shift, which the IME also uses, {i}", i % 2 == 0 ? InputState.English : InputState.Chinese, () => Probe.Tap(LShift, w));
                Set((ShortcutAction.Cycle, "LAlt"));
                Expect("Alt does not open a menu", InputState.English, () => Probe.Tap(LAlt, w));
                Set((ShortcutAction.Cycle, "LShift x2"));
                Expect("rebinding shortcuts preserves English", InputState.English, () => { });
                Expect("start double tap test in Chinese", InputState.Chinese, () => engine.Run(ShortcutAction.Chinese, Environment.TickCount64));
                for (int i = 0; i < 8; i++)
                    Expect($"double Shift cycles, {i}", i % 2 == 0 ? InputState.English : InputState.Chinese, () => { Probe.Tap(LShift, w, 20 + 15 * (i / 2)); Probe.Tap(LShift, w, 20 + 15 * (i / 2)); });
                Set((ShortcutAction.ToggleEnabled, "LShift x2"));
                Expect("double Shift for something else keeps the state", InputState.Chinese, () => { Probe.Tap(LShift, w); Probe.Tap(LShift, w); });

                Set();
                for (int i = 0; i < 3; i++)
                {
                    Expect($"shortcut to English, {i}", InputState.English, () => engine.Run(ShortcutAction.English, Environment.TickCount64));
                    Expect($"then the IME's own Shift, {i}", InputState.Chinese, () => Probe.Tap(LShift, w, 40 + 40 * i));
                    Expect($"and once more, {i}", InputState.English, () => Probe.Tap(LShift, w, 40 + 40 * i));
                    Expect($"shortcut to Chinese, {i}", InputState.Chinese, () => engine.Run(ShortcutAction.Chinese, Environment.TickCount64));
                }

                Probe.Tap(0x14, w); Thread.Sleep(500);
                bool? first = caps;
                Probe.Tap(0x14, w); Thread.Sleep(500);
                Check($"Caps Lock is noticed: {first}, then {caps}", first is not null && caps is not null && first != caps);
            }
            finally { try { host.Kill(); } catch { } }
        }

        // Needs two Chinese input methods, one of them WeChat Input: its candidate window tells the two apart.
        void Methods()
        {
            var methods = InputMethods.Choices(0x0804);
            var weChat = methods.FirstOrDefault(m => ChineseIme.Classify(m.Id.Clsid) == ImeKind.WeChat);
            var other = methods.FirstOrDefault(m => m != weChat);
            if (weChat is null || other is null) { Check("two Chinese input methods are turned on", false); return; }
            InputState wZh = InputStates.ForMethod(weChat.Id, InputState.Chinese), wEn = InputStates.ForMethod(weChat.Id, InputState.English);
            InputState oZh = InputStates.ForMethod(other.Id, InputState.Chinese), oEn = InputStates.ForMethod(other.Id, InputState.English);
            Console.WriteLine($"  {weChat.Name} and {other.Name}");
            store.SetAppRule("ImeProbe.exe", "", oZh);
            store.Update(c => c with { Cycle = [wZh, oZh] });
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 1000; i++) InputMethods.Active();
            Console.WriteLine($"  asking for the active method: {clock.Elapsed.TotalMilliseconds / 1000:0.000} ms");
            InputMethods.Activate(weChat.Id);
            using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:"));
                Thread.Sleep(500);
                Probe.Focus(w);
                void Expect(string name, InputState want, Action act)
                {
                    act();
                    Thread.Sleep(900);
                    Probe.Key(0x1B, w); Probe.Key(0x78, w);
                    foreach (char c in "NIHAO") Send(c, w);
                    Thread.Sleep(350);
                    bool weChatList = false;
                    Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && Native.ClassName(h).StartsWith("WeType.NativeCandidate")) weChatList = true; return true; }, 0);
                    Send(' ', w); Thread.Sleep(250);
                    string text = Native.WindowText(w)[4..];
                    bool chinese = want.General() == InputState.Chinese;
                    Check($"{name}: {(status is null ? "" : InputStates.Text(status.State))}, typed '{text}', WeChat candidates {weChatList}",
                        status?.State.General() == want && text.Length > 0 && text.Any(Han) == chinese && weChatList == (want == wZh));
                }
                Action Ask(InputState state) => () => engine.Run((ShortcutAction)(int)state, Environment.TickCount64);
                Expect("rule for the second one", oZh, () => { });
                foreach (var (name, state) in new[] { ("WeChat Chinese", wZh), ("other English", oEn), ("WeChat English", wEn), ("other Chinese", oZh), ("other English", oEn), ("English keyboard", InputState.EnglishKeyboard), ("other Chinese", oZh), ("English keyboard", InputState.EnglishKeyboard), ("WeChat Chinese", wZh) })
                    Expect("switch to " + name, state, Ask(state));
                Expect("cycle", oZh, () => engine.Run(ShortcutAction.Cycle, Environment.TickCount64));
                Expect("cycle back", wZh, () => engine.Run(ShortcutAction.Cycle, Environment.TickCount64));
                Expect("just English keeps the method", wEn, Ask(InputState.English));
                Expect("other Chinese", oZh, Ask(oZh));
                Expect("just English keeps the other method", oEn, Ask(InputState.English));
                Expect("just Chinese keeps it too", oZh, Ask(InputState.Chinese));

                store.SetAppPunctuation("ImeProbe.exe", "", true);
                Thread.Sleep(700);
                Punctuation(other.Name, w, () => Native.WindowText(w)[4..], () => { Probe.Key(0x1B, w); Probe.Key(0x78, w); });
                store.SetAppPunctuation("ImeProbe.exe", "", false);
                Thread.Sleep(700);

                var before = status?.State;
                Probe.Chord([0x5B], 0x20, w); Thread.Sleep(1500);
                Probe.Focus(w); Thread.Sleep(500);
                Check($"Win+Space is noticed: {InputStates.Text(before ?? 0)} to {InputStates.Text(status?.State ?? 0)}", status?.State is { } now && now != before && now != InputState.Unknown);
                foreach (var state in new[] { wZh, oZh })
                    for (int presses = 1; presses <= 3; presses++)
                    {
                        engine.Run((ShortcutAction)(int)state, Environment.TickCount64); Thread.Sleep(700);
                        for (int i = 0; i < presses; i++) { Probe.Chord([0x5B], 0x20, w); Thread.Sleep(700); Probe.Focus(w); }
                        Expect($"Win+Space x{presses}, then back to {InputStates.Text(state)[^8..]}", state, Ask(state));
                    }
            }
            finally { try { host.Kill(); } catch { } InputMethods.Activate(weChat.Id); }
        }

        // How often does punctuation between two words get lost or misplaced in a browser?
        void Often(string name, nint w, Func<string> read, Action clear)
        {
            Probe.Focus(w); Thread.Sleep(1500);
            foreach (var (keys, want) in new[] { ("NIHAO,NIHAO", "你好,你好"), ("NIHAO ,NIHAO", "你好,你好") })
                foreach (int pause in new[] { 25, 60 })
                {
                    var wrong = new List<string>();
                    for (int i = 0; i < 20; i++)
                    {
                        clear(); Thread.Sleep(150);
                        foreach (char c in keys) Probe.Key(Vk(c), w, pause);
                        Thread.Sleep(150); Probe.Key(0x20, w); Thread.Sleep(400 + Probe.Extra / 2);
                        if (read() is var text && text != want) wrong.Add(text);
                    }
                    Check($"{name} {keys} 20 times with {pause} ms between keys, wrong: {wrong.Count} {string.Join(" | ", wrong.Distinct())}", wrong.Count == 0);
                }
        }

        void Chrome(bool often = false)
        {
            string page = Path.Combine(dir, "features.html");
            File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>IPP:</title><textarea id=t autofocus style='width:90%;height:80%'></textarea><script>t.oninput=()=>document.title='IPP:'+t.value;t.onkeydown=e=>{if(e.key=='F9'){t.value='';document.title='IPP:'}}</script>");
            using var process = Process.Start(new ProcessStartInfo(new[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", Probe.Edge }.First(File.Exists), $"--user-data-dir=\"{Path.Combine(dir, "chrome2")}\" --no-first-run --no-default-browser-check --window-size=600,300 --app=\"file:///{page.Replace('\\', '/')}\"") { UseShellExecute = false })!;
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPP:"));
                Thread.Sleep(1000);
                Action<string, nint, Func<string>, Action> check = often ? Often : Punctuation;
                check("Chrome", w, () => Native.WindowText(w)[4..], () => { Probe.Key(0x1B, w); Probe.Key(0x78, w); });
            }
            finally { try { process.Kill(true); } catch { } }
        }

        void Firefox()
        {
            const string Exe = @"C:\Program Files\Mozilla Firefox\firefox.exe";
            string page = Path.Combine(dir, "features.html");
            File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>IPP:</title><textarea id=t autofocus style='width:90%;height:300px'></textarea><script>t.oninput=()=>document.title='IPP:'+t.value;t.onkeydown=e=>{if(e.key=='F9'){t.value='';document.title='IPP:'}}</script>");
            using var process = Process.Start(new ProcessStartInfo(Exe, EngineProbe.Arguments(Exe, dir, $"\"file:///{page.Replace('\\', '/')}\"")) { UseShellExecute = false })!;
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPP:"));
                Thread.Sleep(2000);
                Punctuation("Firefox", w, () => Native.WindowText(w)[4..].Split(" \u2014 ")[0], () => { Probe.Key(0x1B, w); Probe.Key(0x78, w); });
            }
            finally { try { process.Kill(true); } catch { } }
        }

        void Terminal()
        {
            string output = Path.Combine(dir, "features.txt"), script = Path.Combine(dir, "features.ps1");
            File.WriteAllText(script, $"while($true){{ $x = Read-Host; if($x -eq 'q'){{break}}; [IO.File]::WriteAllText('{output}', $x) }}");
            Process.Start(new ProcessStartInfo("wt.exe", $"-w new --title InputPilotProbe --suppressApplicationTitle pwsh -NoProfile -File \"{script}\"") { UseShellExecute = true });
            nint w = Probe.WaitWindow(h => Native.WindowText(h) == "InputPilotProbe");
            Thread.Sleep(1500);
            Punctuation("Terminal", w,
                () => { Probe.Key(0x0D, w); Thread.Sleep(200); return File.Exists(output) ? File.ReadAllText(output) : ""; },
                () => File.Delete(output));
            new ImeController().Apply(ImeController.FocusTarget(w), InputState.EnglishKeyboard);
            Probe.Key('Q', w); Probe.Key(0x0D, w);
        }

        void Check(string name, bool ok)
        {
            total++;
            if (ok) pass++;
            Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}");
        }
    }

    private static bool Han(char c) => c is >= '一' and <= '鿿';
    private static void Send(char c, nint w) => Probe.Key(Vk(c), w);
    internal static int Vk(char c) => c switch
    {
        ',' => 0xBC, '.' => 0xBE, '/' => 0xBF, ';' => 0xBA, '\'' => 0xDE, '[' => 0xDB, ']' => 0xDD, '\\' => 0xDC, '-' => 0xBD, _ => c,
    };
}
