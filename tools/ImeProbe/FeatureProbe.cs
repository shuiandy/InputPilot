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
        foreach (string p in new[] { "ImeProbe.exe", "chrome.exe", "WindowsTerminal.exe" })
        {
            store.SetAppRule(p, p, InputState.Chinese);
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
        hotkeys.Pressed += a => { pressed = a; if (a != ShortcutAction.ToggleEnabled) engine.Request((InputState)(int)a); };
        engine.Start();

        if (part == "win32") using (var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!)
        {
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:"));
                Thread.Sleep(500);
                string Read() => Native.WindowText(w)[4..];
                void Clear() { Probe.Key(0x1B, w); Probe.Key(0x78, w); }
                Punctuation("Win32", w, Read, Clear);
                Expect("partial highlight keeps text", w, Read, Clear, "NIHAO>,", t => t.Length > 1 && !t.Any(char.IsAsciiLetter));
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
                Expect("switched off gives Chinese punctuation", w, Read, Clear, "NIHAO,", t => t == "你好，");
            }
            finally { try { host.Kill(); } catch { } }
        }
        if (part == "chrome") Chrome();
        if (part == "terminal") Terminal();
        Console.WriteLine($"Features: {pass}/{total} passed");
        return pass == total;

        void Punctuation(string name, nint w, Func<string> read, Action clear)
        {
            Probe.Focus(w);
            for (int i = 0; i < 200 && !(status?.Context.Window == w && status.State == InputState.Chinese); i++) Thread.Sleep(10);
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
            Thread.Sleep(pause == 0 ? 600 : 250);
            string text = read();
            Check($"{name} -> '{text}' (state {status?.State})", good(text) && status?.State == InputState.Chinese);
            if (status?.State != InputState.Chinese) new ImeController().Apply(ImeController.FocusTarget(w), InputState.Chinese);
        }

        void Chrome()
        {
            string page = Path.Combine(dir, "features.html");
            File.WriteAllText(page, "<!doctype html><meta charset=utf-8><title>IPP:</title><textarea id=t autofocus style='width:90%;height:80%'></textarea><script>t.oninput=()=>document.title='IPP:'+t.value;t.onkeydown=e=>{if(e.key=='F9'){t.value='';document.title='IPP:'}}</script>");
            using var process = Process.Start(new ProcessStartInfo(@"C:\Program Files\Google\Chrome\Application\chrome.exe", $"--user-data-dir=\"{Path.Combine(dir, "chrome2")}\" --no-first-run --no-default-browser-check --window-size=600,300 --app=\"file:///{page.Replace('\\', '/')}\"") { UseShellExecute = false })!;
            try
            {
                nint w = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPP:"));
                Thread.Sleep(1000);
                Punctuation("Chrome", w, () => Native.WindowText(w)[4..], () => { Probe.Key(0x1B, w); Probe.Key(0x78, w); });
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
    private static int Vk(char c) => c switch
    {
        ',' => 0xBC, '.' => 0xBE, '/' => 0xBF, ';' => 0xBA, '\'' => 0xDE, '[' => 0xDB, ']' => 0xDD, '\\' => 0xDC, '-' => 0xBD, _ => c,
    };
}
