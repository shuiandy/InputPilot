using System.Diagnostics;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;
using Interop.UIAutomationClient;

/// <summary>
/// Types into a real Claude Code session in its own Windows Terminal window. Enter is pressed only for shell
/// commands and for the one short question of the "ask" part, never on a dialog of Claude Code.
/// </summary>
static class ClaudeProbe
{
    public static bool Run(string dir, string folder, bool ask)
    {
        const string Terminal = "CASCADIA_HOSTING_WINDOW_CLASS";
        var store = new ConfigStore(Path.Combine(dir, "config"));
        store.SetAppRule("WindowsTerminal.exe", "Terminal", InputState.EnglishKeyboard);
        store.SetAppPunctuation("WindowsTerminal.exe", "Terminal", true);
        store.SetTerminalRule("pwsh", InputState.English);
        store.SetTerminalRule("claude", InputState.Chinese);

        EngineStatus? status = null;
        var history = new List<string>();
        var since = Stopwatch.StartNew();
        using var engine = new SwitchEngine(store);
        engine.StatusChanged += s => { status = s; lock (history) history.Add($"{since.ElapsedMilliseconds}:{s.Context.Programs.Replace('\n', '<')}={s.State}"); };
        engine.Failed += e => Console.WriteLine("engine error: " + e);
        int pass = 0, total = 0;
        var before = new HashSet<nint>();
        Native.EnumWindows((h, _) => { if (Native.ClassName(h) == Terminal) before.Add(h); return true; }, 0);
        var uia = new CUIAutomation8();
        string tag = "ipc" + Environment.ProcessId;
        nint w = 0;

        string Shell(string name)
        {
            // A session started from inside another one behaves differently, so its variables are removed first.
            string file = Path.Combine(dir, name + ".ps1");
            File.WriteAllText(file, $"$PID | Set-Content '{Path.Combine(dir, name + ".pid")}'\nGet-ChildItem env: | Where-Object Name -like 'CLAUDE*' | Remove-Item\nSet-Location '{folder}'");
            return $"pwsh -NoProfile -NoExit -File \"{file}\"";
        }

        try
        {
            Wt("new-tab " + Shell("a"));
            w = Probe.WaitWindow(h => Native.ClassName(h) == Terminal && !before.Contains(h));
            if (w == 0) { Console.WriteLine("terminal window not found"); return false; }
            Probe.Focus(w);
            engine.Start();
            Expect("shell", InputState.English, "pwsh");
            if (!Launch("claude\r")) return false;
            Typing("first session");

            // Claude Code changes the window title while it works, which wakes the engine up.
            if (ask)
            {
                Clear();
                Keys("ZHIHUIFUSHOUDAO ");
                Probe.Key(0x0D, w);
                bool steady = true;
                for (int i = 0; i < 100; i++) { Thread.Sleep(100); steady &= status?.State == InputState.Chinese; }
                Check("the state stays Chinese while it answers", steady);
                Typing("after an answer");
                new ImeController().Apply(ImeController.FocusTarget(w), InputState.English);
                Clear();
                Keys("OK");
                Probe.Key(0x0D, w);
                Thread.Sleep(10000);
                Check("a manual change survives an answer", new ImeController().Read(ImeController.FocusTarget(w)).State == InputState.English);
            }

            Wt("split-pane " + Shell("b"));
            Expect("shell next to it", InputState.English, "pwsh");
            Wt("move-focus left");
            Expect("back to Claude Code", InputState.Chinese, "claude");
            Typing("in a pane");
            Wt("move-focus right");
            Expect("shell again", InputState.English, "pwsh");
            if (!Launch("claude\r")) return false;
            Typing("two sessions side by side");
            Clear();
            Probe.Chord(0x11, 'C', w); Thread.Sleep(300); Probe.Chord(0x11, 'C', w);
            Expect("one session ended", InputState.English, "pwsh");
            Wt("move-focus left");
            Expect("the other one still runs", InputState.Chinese, "claude");
        }
        finally
        {
            foreach (string file in Directory.GetFiles(dir, "*.pid")) TerminalProbe.End(uint.Parse(File.ReadAllText(file)));
            Native.EnumWindows((h, _) => { if (Native.ClassName(h) == Terminal && !before.Contains(h)) Native.PostMessageW(h, 0x0010, 0, 0); return true; }, 0);
        }
        Console.WriteLine($"Claude Code: {pass}/{total} passed");
        return pass == total;

        bool Launch(string command)
        {
            Thread.Sleep(500);
            Keys(command.TrimEnd('\r').ToUpperInvariant());
            Probe.Key(0x0D, w);
            Expect("Claude Code starts", InputState.Chinese, "claude");
            string text = "";
            for (int i = 0; i < 200 && !text.Contains("Claude Code v"); i++) { Thread.Sleep(100); text = Screen(); }
            Thread.Sleep(2500);
            text = Screen();
            if (text.Contains("trust", StringComparison.OrdinalIgnoreCase) || !text.Contains('❯'))
            {
                Console.WriteLine("Claude Code is not at its prompt; nothing typed. Screen:\n" + text.Trim());
                return false;
            }
            return true;
        }

        void Typing(string where)
        {
            foreach (var (keys, want) in new[] { ("NIHAO ", "你好"), ("NIHAO,", "你好,"), ("NIHAO^/", "你好?"), ("XI'AN,NIHAO.", "西安,你好."), ("/", "/"), ("NIHAO ^2", "你好@") })
            {
                Clear();
                for (int i = 0; i < keys.Length; i++)
                    if (keys[i] == '^') Probe.Chord([0x10], FeatureProbe.Vk(keys[++i]), w);
                    else Probe.Key(FeatureProbe.Vk(keys[i]), w);
                Thread.Sleep(700);
                string input = Input();
                Check($"{where}, {keys} -> '{input}' ({status?.State})", input == want);
            }
            Clear();
        }

        void Clear()
        {
            if (Native.GetForegroundWindow() != w) Probe.Focus(w);
            Probe.Chord(0x11, 'U', w);
            Thread.Sleep(300);
        }

        void Keys(string keys) { foreach (char c in keys) Probe.Key(FeatureProbe.Vk(c), w); }

        // The line being edited is the last one that starts with the prompt sign.
        string Input() => Screen().Split('\n').LastOrDefault(l => l.TrimStart('│', ' ').StartsWith('❯'))?.Split('❯', 2)[1].Trim('│', ' ', '\u00A0', '\r').Split("    ")[0].Trim() ?? "(no prompt)";

        string Screen()
        {
            var pane = uia.GetFocusedElement();
            if (pane?.CurrentClassName != "TermControl" || pane.GetCurrentPattern(10014) is not IUIAutomationTextPattern pattern) return "";
            var ranges = pattern.GetVisibleRanges();
            return string.Join('\n', Enumerable.Range(0, ranges.Length).Select(i => ranges.GetElement(i).GetText(20000))).Replace("\r\n", "\n").Replace('\r', '\n');
        }

        void Expect(string name, InputState state, string program)
        {
            since.Restart(); lock (history) history.Clear();
            bool Right() => status is { } s && s.State == state && s.Context.Programs.Split('\n')[0] == program;
            while (since.ElapsedMilliseconds < 8000 && !Right()) Thread.Sleep(20);
            long took = since.ElapsedMilliseconds;
            Thread.Sleep(700);
            Check($"{name} ({took} ms; now {status?.State}, {status?.Context.Programs.Replace('\n', '<')})", Right());
            if (!Right()) lock (history) Console.WriteLine("       " + string.Join("  ", history));
        }

        void Wt(string arguments) => Process.Start(new ProcessStartInfo("wt.exe", $"-w {tag} {arguments}") { UseShellExecute = true });
        void Check(string name, bool ok) { total++; if (ok) pass++; Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}"); }
    }
}
