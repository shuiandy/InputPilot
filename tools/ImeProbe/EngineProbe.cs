using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;

/// <summary>Runs the real engine against a separate test window and two real browser tabs, and types into them.</summary>
static class EngineProbe
{
    private const string Page = "<!doctype html><meta charset=utf-8><title>IPP:</title><textarea id=t autofocus style='width:90%;height:300px'></textarea><script>t.oninput=()=>document.title='IPP:'+t.value;onkeydown=e=>{if(e.key=='F9'){t.value='';t.focus();document.title='IPP:'}}</script>";

    public static void HostWindow()
    {
        var form = new Form { Text = "IPW:", Width = 500, Height = 200, StartPosition = FormStartPosition.CenterScreen };
        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true };
        box.TextChanged += (_, _) => form.Text = "IPW:" + box.Text;
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.F9) box.Clear(); };
        form.Controls.Add(box);
        Application.Run(form);
    }

    public static bool Run(string dir, int cycles, string chrome)
    {
        if (!File.Exists(chrome)) { Console.WriteLine($"{chrome} is missing"); return false; }
        Console.WriteLine(Path.GetFileName(chrome));

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Serve(listener);

        var store = new ConfigStore(Path.Combine(dir, "config"));
        store.SetAppRule("ImeProbe.exe", "Probe", InputState.Chinese);
        store.SetSiteRule("localhost", InputState.English);
        store.SetSiteRule("127.0.0.1", InputState.Chinese);
        store.Update(c => c with { AddressBar = InputState.EnglishKeyboard });

        EngineStatus? status = null;
        var clock = Stopwatch.StartNew();
        using var engine = new SwitchEngine(store);
        engine.StatusChanged += s => status = s;
        engine.Failed += e => Console.WriteLine("engine error: " + e);

        using var host = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "window") { UseShellExecute = false })!;
        using var browser = Process.Start(new ProcessStartInfo(chrome, $"--user-data-dir=\"{Path.Combine(dir, "chrome")}\" --no-first-run --no-default-browser-check --window-size=800,500 http://localhost:{port}/ http://127.0.0.1:{port}/") { UseShellExecute = false })!;
        int pass = 0, total = 0; var latency = new List<long>();
        try
        {
            nint form = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPW:"));
            nint web = Probe.WaitWindow(h => Native.WindowText(h).StartsWith("IPP:"));
            if (form == 0 || web == 0) { Console.WriteLine($"windows missing: form={form} web={web}"); return false; }
            Thread.Sleep(1500);
            engine.Start();
            for (int i = 0; i < cycles; i++)
            {
                Step("program rule", InputState.Chinese, () => Probe.Focus(form), form, "IPW:");
                Step("site rule localhost", InputState.English, () => { Probe.Focus(web); Probe.Chord(0x11, '1', web); }, web, "IPP:");
                Step("site rule 127.0.0.1", InputState.Chinese, () => Probe.Chord(0x11, '2', web), web, "IPP:");
                Step("back to localhost", InputState.English, () => Probe.Chord(0x11, '1', web), web, "IPP:");
            }

            // A manual change must stick while the user stays, and the rule must return on re-entry.
            Probe.Focus(form); Wait(InputState.Chinese); Thread.Sleep(600);
            new ImeController().Apply(ImeController.FocusTarget(form), InputState.English);
            Thread.Sleep(1200);
            Check("manual change is kept", new ImeController().Read(ImeController.FocusTarget(form)).State == InputState.English);
            Probe.Focus(web); Thread.Sleep(400);
            Step("rule returns on re-entry", InputState.Chinese, () => Probe.Focus(form), form, "IPW:");

            Probe.Focus(web); Thread.Sleep(400);
            Probe.Chord(0x11, 'L', web);
            Check("address bar", Wait(InputState.EnglishKeyboard) && status!.Context.AddressBar);
        }
        finally
        {
            try { host.Kill(); } catch { }
            try { browser.Kill(true); } catch { }
            listener.Stop();
        }
        latency.Sort();
        Console.WriteLine($"Engine: {pass}/{total} passed, switch latency median {latency[latency.Count / 2]}ms, max {latency[^1]}ms");
        return pass == total;

        void Step(string name, InputState wanted, Action enter, nint hwnd, string prefix)
        {
            status = null;
            enter();
            long start = clock.ElapsedMilliseconds;
            bool reached = Wait(wanted);
            latency.Add(clock.ElapsedMilliseconds - start);
            Probe.Key(0x78, hwnd); // F9 clears the box
            Thread.Sleep(80);
            foreach (char c in "NIHAO ") Probe.Key(c, hwnd);
            Thread.Sleep(250);
            string text = Native.WindowText(hwnd)[prefix.Length..].Split([" - ", " 和另外", " and 1 more"], StringSplitOptions.None)[0].Trim();
            bool chinese = text.Any(c => c >= 0x4E00 && c <= 0x9FFF);
            Check($"{name} (typed '{text}', status {status?.State}, site {status?.Context.Site})",
                reached && text.Length > 0 && chinese == (wanted == InputState.Chinese));
        }

        bool Wait(InputState wanted)
        {
            for (int i = 0; i < 150; i++) { if (status?.State == wanted) return true; Thread.Sleep(10); }
            return false;
        }

        void Check(string name, bool ok)
        {
            total++;
            if (ok) pass++; else Console.WriteLine("  FAIL " + name);
        }
    }

    private static async Task Serve(TcpListener listener)
    {
        byte[] body = Encoding.UTF8.GetBytes(Page);
        byte[] head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync();
                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        var stream = client.GetStream();
                        await stream.ReadAsync(new byte[8192]);
                        await stream.WriteAsync(head);
                        await stream.WriteAsync(body);
                    }
                });
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
    }
}
