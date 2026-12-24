using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;
using InputPilot.Core.Terminal;

/// <summary>Opens its own Windows Terminal window with tabs and panes and checks which rule the engine applies.</summary>
static class TerminalProbe
{
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    /// <summary>Ends a shell and its programs. Exit code 0 makes the terminal close the tab instead of keeping it open.</summary>
    internal static void End(uint shell)
    {
        var processes = new SystemProcesses();
        processes.Refresh();
        foreach (var child in processes.All().Where(p => p.Parent == shell && processes.StartTime(p.Id) >= processes.StartTime(shell))) End(child.Id);
        nint handle = OpenProcess(1, false, shell);
        if (handle == 0) return;
        TerminateProcess(handle, 0);
        CloseHandle(handle);
    }

    public static bool Run(string dir, string part)
    {
        bool manyPanes = part == "panes";
        const string Terminal = "CASCADIA_HOSTING_WINDOW_CLASS";
        var store = new ConfigStore(Path.Combine(dir, "config"));
        store.SetAppRule("WindowsTerminal.exe", "Terminal", InputState.EnglishKeyboard);
        store.SetTerminalRule("pwsh", InputState.English);
        store.SetTerminalRule("python", InputState.Chinese);
        store.SetTerminalRule("vim", InputState.Chinese);
        store.SetTerminalRule("demo-cli", InputState.Chinese);

        string Shell(string name, string body)
        {
            string file = Path.Combine(dir, name + ".ps1");
            File.WriteAllText(file, $"$PID | Set-Content '{Path.Combine(dir, name + ".pid")}'\n{body}");
            return $"pwsh -NoProfile -NoExit -File \"{file}\"";
        }
        string package = Directory.CreateDirectory(Path.Combine(dir, "node_modules", "@demo", "demo-cli")).FullName;
        File.WriteAllText(Path.Combine(package, "index.js"), "console.log('demo running'); setInterval(() => {}, 1000)");

        EngineStatus? status = null;
        using var engine = new SwitchEngine(store);
        var history = new List<string>();
        var since = Stopwatch.StartNew();
        engine.StatusChanged += s => { status = s; lock (history) history.Add($"{since.ElapsedMilliseconds}:{s.Context.Process}/{s.Context.Programs.Replace('\n', '<')}={s.State}"); };
        engine.Failed += e => Console.WriteLine("engine error: " + e);
        int pass = 0, total = 0;
        var before = new HashSet<nint>();
        Native.EnumWindows((h, _) => { if (Native.ClassName(h) == Terminal) before.Add(h); return true; }, 0);
        string tag = "ip" + Environment.ProcessId;
        try
        {
            Wt("new-tab " + Shell("a", "python -q"));
            nint w = Probe.WaitWindow(h => Native.ClassName(h) == Terminal && !before.Contains(h));
            if (w == 0) { Console.WriteLine("terminal window not found"); return false; }
            engine.Start();
            Probe.Focus(w);
            Expect("python, only pane", InputState.Chinese, "python");
            if (!manyPanes)
            {
                Type("exit()\r", InputState.English);
                Expect("python ended, back in the shell", InputState.English, "pwsh");
                Type("git --version\r", null);
                Thread.Sleep(600);
                Check("short command keeps the shell's rule", status?.State == InputState.English);
                Type("python -q\r", null);
                Expect("python started again", InputState.Chinese, "python");
                Type("exit()\r", InputState.English);
                Expect("ended again", InputState.English, "pwsh");
                new ImeController().Apply(ImeController.FocusTarget(w), InputState.Chinese);
                Thread.Sleep(1000);
                Check("manual change is kept", new ImeController().Read(ImeController.FocusTarget(w)).State == InputState.Chinese);
            }
            else
            {
                Wt("split-pane " + Shell("b", "'idle shell'"));
                Expect("second pane, idle shell", InputState.English, "pwsh");
                Wt("move-focus left");
                Expect("back to the python pane", InputState.Chinese, "python");
                Wt("new-tab " + Shell("c", $"node \"{package}\\index.js\""));
                Expect("new tab, npm program", InputState.Chinese, "demo-cli");
                Wt("split-pane " + Shell("d", "& 'C:\\Program Files\\Git\\usr\\bin\\vim.exe' -u NONE"));
                Expect("vim, full screen program", InputState.Chinese, "vim");
                Wt("new-tab " + Shell("e", "'idle shell'"));
                Expect("shell that looks like another one", InputState.English, "pwsh");
                Wt($"new-tab cmd /k echo {tag}");
                Expect("cmd without a rule uses the terminal's", InputState.EnglishKeyboard, "cmd");
                Wt("focus-tab -t 1");
                Expect("tab with vim again", InputState.Chinese, "vim");
            }
            var reader = new TerminalReader();
            reader.Read(w);
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 50; i++) reader.Read(w);
            Console.WriteLine($"one look at the terminal: {clock.Elapsed.TotalMilliseconds / 50:0.0} ms");
            var processes = new SystemProcesses();
            clock.Restart(); for (int i = 0; i < 50; i++) processes.Refresh();
            Console.WriteLine($"  of which process list: {clock.Elapsed.TotalMilliseconds / 50:0.0} ms ({processes.All().Count} processes)");
            var uia = new Interop.UIAutomationClient.CUIAutomation8();
            clock.Restart(); for (int i = 0; i < 50; i++) uia.GetFocusedElement().GetRuntimeId();
            Console.WriteLine($"  of which focused pane: {clock.Elapsed.TotalMilliseconds / 50:0.0} ms");
            clock.Restart(); ConsoleScreens.Read([(uint)Environment.ProcessId]);
            Console.WriteLine($"helper process: {clock.ElapsedMilliseconds} ms");
            Console.WriteLine("running: " + string.Join(", ", TerminalReader.Running()));

            void Type(string text, InputState? first)
            {
                if (first is { } state) new ImeController().Apply(ImeController.FocusTarget(w), state);
                foreach (char c in text)
                    if (c is '(') Probe.Chord(0x10, '9', w);
                    else if (c is ')') Probe.Chord(0x10, '0', w);
                    else Probe.Key(c switch { '\r' => 0x0D, '-' => 0xBD, _ => char.ToUpperInvariant(c) }, w);
            }

            void Expect(string name, InputState state, string program)
            {
                since.Restart(); lock (history) history.Clear();
                var clock = Stopwatch.StartNew();
                bool Right() => status is { } s && s.State == state && s.Context.Programs.Split('\n')[0] == program;
                while (clock.ElapsedMilliseconds < 6000 && !Right()) Thread.Sleep(20);
                long took = clock.ElapsedMilliseconds;
                Thread.Sleep(700); // it must also stay that way
                Check($"{name} ({took} ms; now {status?.State}, {status?.Context.Programs.Replace('\n', '<')})", Right());
                if (!Right()) lock (history) Console.WriteLine("       " + string.Join("  ", history) + $"  front: {Native.ClassName(Native.GetForegroundWindow())} ours={Native.GetForegroundWindow() == w}");
            }
        }
        finally
        {
            foreach (string file in Directory.GetFiles(dir, "*.pid"))
                End(uint.Parse(File.ReadAllText(file)));
            var left = new SystemProcesses();
            left.Refresh();
            foreach (var p in left.All().Where(p => p.Name == "cmd.exe" && left.CommandLine(p.Id)?.EndsWith($"/k echo {tag}") == true))
                End(p.Id);
            // Only windows of the test are closed: it had no other tabs than the ones opened above.
            Native.EnumWindows((h, _) => { if (Native.ClassName(h) == Terminal && !before.Contains(h)) Native.PostMessageW(h, 0x0010, 0, 0); return true; }, 0);
        }
        Console.WriteLine($"Terminal rules: {pass}/{total} passed");
        return pass == total;

        void Wt(string arguments) => Process.Start(new ProcessStartInfo("wt.exe", $"-w {tag} {arguments}") { UseShellExecute = true });
        void Check(string name, bool ok) { total++; if (ok) pass++; Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}"); }
    }
}
