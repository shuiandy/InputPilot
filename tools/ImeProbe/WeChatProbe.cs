using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;
using Interop.UIAutomationClient;

/// <summary>
/// Types into the search box of the real WeChat, which must be logged in. Text must never reach a contact: before
/// every key UI Automation has to say that the search box has the focus, and Enter is never pressed.
/// Nothing read from WeChat is printed except the text of the search box.
/// </summary>
static class WeChatProbe
{
    private static readonly CUIAutomation8 Uia = new();

    public static bool Run(string dir)
    {
        string? exe = Process.GetProcessesByName("Weixin").Select(p => Native.ProcessPath((uint)p.Id)).FirstOrDefault(p => p is not null);
        if (exe is null) { Console.WriteLine("WeChat is not running"); return false; }
        bool Main(nint h) => (Native.WindowText(h) is "微信" or "Weixin" or "WeChat") && Owner(h).Equals(exe, StringComparison.OrdinalIgnoreCase);
        nint w = 0;
        Native.EnumWindows((h, _) => { if (Native.IsWindowVisible(h) && Main(h)) { w = h; return false; } return true; }, 0);
        bool wasOpen = w != 0;
        if (!wasOpen) { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); w = Probe.WaitWindow(Main); }
        if (w == 0) { Console.WriteLine("WeChat window not found"); return false; }

        var store = new ConfigStore(Path.Combine(dir, "config"));
        store.SetAppRule("Weixin.exe", "WeChat", Probe.Chinese);
        store.SetAppRule("ImeProbe.exe", "Probe", InputState.EnglishKeyboard);
        EngineStatus? status = null;
        using var engine = new SwitchEngine(store);
        engine.StatusChanged += s => status = s;
        engine.Failed += e => Console.WriteLine("engine error: " + e);
        int pass = 0, total = 0;
        using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
        try
        {
            nint other = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:"));
            engine.Start();
            for (int i = 0; i < 3; i++)
            {
                Leave();
                if (!Enter(Probe.Chinese)) return false;
                Types("NIHAO ", "你好");
            }

            new ImeController().Apply(ImeController.FocusTarget(w), Probe.English);
            Thread.Sleep(1200);
            Types("NIHAO", "nihao", "a manual change is kept");
            Leave();
            if (!Enter(Probe.Chinese)) return false;
            Types("NIHAO ", "你好", "the rule returns on re-entry");

            store.SetAppPunctuation("Weixin.exe", "WeChat", true);
            Thread.Sleep(700);
            foreach (var (keys, want) in new[] { ("NIHAO,", "你好,"), ("NIHAO^/", "你好?"), (",.;", ",.;"), ("^9NIHAO^0", "(你好)"), ("XI'AN,NIHAO.", "西安,你好.") })
                Types(keys, want, "English punctuation");
            store.SetAppPunctuation("Weixin.exe", "WeChat", false);
            Thread.Sleep(700);
            Types("NIHAO,", "你好，", "Chinese punctuation");

            store.SetAppRule("Weixin.exe", "WeChat", Probe.English);
            Leave();
            if (!Enter(Probe.English)) return false;
            Types("NIHAO", "nihao");

            void Leave()
            {
                Probe.Focus(other);
                Reached(InputState.EnglishKeyboard);
                Thread.Sleep(300);
            }
        }
        finally
        {
            if (Native.GetForegroundWindow() == w && InSearch()) { Clear(); if (InSearch()) Probe.Key(0x1B, w); }
            try { host.Kill(); } catch { }
            Thread.Sleep(200);
            if (!wasOpen) Native.PostMessageW(w, 0x0010, 0, 0); // closing it puts it back in the tray
        }
        Console.WriteLine($"WeChat: {pass}/{total} passed");
        return pass == total;

        bool Enter(InputState wanted)
        {
            if (!Probe.Focus(w)) { Console.WriteLine("could not get focus"); return false; }
            var clock = Stopwatch.StartNew();
            bool reached = Reached(wanted);
            Check($"entering WeChat gives {wanted.General()} ({clock.ElapsedMilliseconds} ms)", reached);
            Probe.Chord(0x11, 'F', w);
            Thread.Sleep(600);
            if (InSearch()) return true;
            Console.WriteLine("The search box did not get the focus (not logged in?); nothing typed.");
            return false;
        }

        bool Reached(InputState wanted)
        {
            for (int i = 0; i < 150; i++) { if (status?.State == wanted) return true; Thread.Sleep(10); }
            return false;
        }

        void Types(string keys, string want, string name = "typing")
        {
            Clear();
            for (int i = 0; i < keys.Length; i++)
            {
                Guard();
                if (keys[i] == '^') Probe.Chord([0x10], FeatureProbe.Vk(keys[++i]), w);
                else Probe.Key(FeatureProbe.Vk(keys[i]), w);
            }
            Thread.Sleep(500);
            Guard();
            string text = Value(Uia.GetFocusedElement());
            Check($"{name}, {keys} -> '{Visible(text)}' ({status?.State.General()})", text == want);
        }

        void Clear()
        {
            Guard(); Probe.Chord(0x11, 'A', w);
            Guard(); Probe.Key(0x08, w);
            Thread.Sleep(200);
        }

        void Guard()
        {
            if (!InSearch()) throw new InvalidOperationException("The search box lost the focus; stopped typing.");
        }

        void Check(string name, bool ok) { total++; if (ok) pass++; Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}"); }
    }

    /// <summary>Shows zero-width characters by their number.</summary>
    private static string Visible(string text) => string.Concat(text.Select(c => c is >= '\u2000' and <= '\u206F' or '\uFEFF' ? $"<{(int)c:X4}>" : c.ToString()));

    private static string Owner(nint h) { Native.GetWindowThreadProcessId(h, out uint pid); return Native.ProcessPath(pid) ?? ""; }

    private static bool InSearch()
    {
        try
        {
            var e = Uia.GetFocusedElement();
            return e is { CurrentClassName: "mmui::XValidatorTextEdit", CurrentName: "搜索" or "Search" };
        }
        catch (COMException) { return false; }
    }

    private static string Value(IUIAutomationElement e) => (e.GetCurrentPattern(10002) as IUIAutomationValuePattern)?.CurrentValue ?? "";
}
