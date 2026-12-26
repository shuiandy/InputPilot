using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace InputPilot.Core.Terminal;

/// <summary>
/// Reads what other consoles show. Reading means attaching to a console, and Windows ends every attached
/// process when a tab is closed, so it happens in a short-lived copy of this program and never in the app itself.
/// </summary>
public static class ConsoleScreens
{
    private const string Argument = "--read-consoles";

    /// <summary>Call first in Main. True means this process was the short-lived copy and has done its work.</summary>
    public static bool RunIfRequested(string[] args)
    {
        if (args.Length < 2 || args[0] != Argument) return false;
        var screens = new Dictionary<uint, string>();
        FreeConsole();
        foreach (string id in args[1..])
            if (uint.TryParse(id, out uint pid) && AttachConsole(pid))
            {
                try { if (ReadScreen() is { } text) screens[pid] = text; }
                finally { FreeConsole(); }
            }
        using var output = Console.OpenStandardOutput();
        JsonSerializer.Serialize(output, screens);
        return true;
    }

    /// <summary>Text on each console's screen by process id. Consoles that could not be read are missing.</summary>
    public static IReadOnlyDictionary<uint, string> Read(IEnumerable<uint> processes)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        start.ArgumentList.Add(Argument);
        foreach (uint pid in processes) start.ArgumentList.Add(pid.ToString());
        using var helper = Process.Start(start)!;
        var output = helper.StandardOutput.ReadToEndAsync();
        if (!output.Wait(1500))
        {
            try { helper.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return new Dictionary<uint, string>();
        }
        try { return JsonSerializer.Deserialize<Dictionary<uint, string>>(output.Result) ?? []; }
        catch (JsonException) { return new Dictionary<uint, string>(); } // the copy was ended along with a closing tab
    }

    /// <summary>Share of lines two screens have in common, from 0 to 1.</summary>
    public static double Similarity(string a, string b)
    {
        var left = Lines(a);
        var right = Lines(b);
        if (left.Count == 0 || right.Count == 0) return left.Count == right.Count ? 1 : 0;
        int total = Math.Max(left.Count, right.Count), common = 0;
        foreach (string line in left) if (right.Remove(line)) common++;
        return (double)common / total;
    }

    // Consoles and UI Automation disagree on padding and on how wide characters fill cells, so compare plain ASCII only.
    private static List<string> Lines(string text) =>
        [.. text.Split('\n').Select(l => new string([.. l.Where(c => c is > ' ' and < (char)127)])).Where(l => l.Length > 0)];

    private static string? ReadScreen()
    {
        nint screen = CreateFileW("CONOUT$", 0xC0000000, 3, 0, 3, 0, 0);
        if (screen == -1) return null;
        try
        {
            if (!GetConsoleScreenBufferInfo(screen, out var info)) return null;
            int width = info.Right - info.Left + 1;
            if (width <= 0 || info.Bottom < info.Top) return null;
            var line = new char[width];
            var text = new StringBuilder();
            for (int y = info.Top; y <= info.Bottom; y++)
            {
                if (ReadConsoleOutputCharacterW(screen, line, (uint)width, (y << 16) | (ushort)info.Left, out uint read)) text.Append(line, 0, (int)read);
                text.Append('\n');
            }
            return text.ToString();
        }
        finally { CloseHandle(screen); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SCREEN_BUFFER_INFO { public short SizeX, SizeY, CursorX, CursorY; public ushort Attributes; public short Left, Top, Right, Bottom, MaxX, MaxY; }
    [DllImport("kernel32.dll")] private static extern bool AttachConsole(uint pid);
    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateFileW(string name, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleScreenBufferInfo(nint screen, out SCREEN_BUFFER_INFO info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool ReadConsoleOutputCharacterW(nint screen, [Out] char[] text, uint length, int origin, out uint read);
}
