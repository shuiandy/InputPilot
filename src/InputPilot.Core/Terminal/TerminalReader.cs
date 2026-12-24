using System.Runtime.InteropServices;
using InputPilot.Core.Interop;
using Interop.UIAutomationClient;

namespace InputPilot.Core.Terminal;

/// <summary>
/// Finds the program in the focused pane of Windows Terminal. Use from a single background thread.
/// Classic console windows are left out: they report a thread that does not own their input, so their state cannot be set.
/// </summary>
/// <remarks>
/// Every pane has a hidden console window owned by the terminal window, which leads to its processes, but
/// nothing links it to the pane on screen. The text does: it is compared once and the pair is then remembered.
/// </remarks>
public sealed class TerminalReader
{
    private const string WindowClass = "CASCADIA_HOSTING_WINDOW_CLASS";
    private const int TextPattern = 10014;
    private const double MinimumMatch = 0.5, ClearLead = 0.2;
    private const long RetryMs = 1000;

    private readonly CUIAutomation8 _automation = new();
    private readonly SystemProcesses _processes = new();
    private readonly Dictionary<string, (nint Console, uint Client)> _panes = [];
    private (string Pane, long At, IReadOnlyList<string>? Names) _unsure;

    /// <summary>Names of the running program, most specific first; null when unknown or not a terminal.</summary>
    public IReadOnlyList<string>? Read(nint window)
    {
        if (Native.ClassName(window) != WindowClass) return null;

        var consoles = Consoles(window);
        if (consoles.Count == 0) return null;
        try
        {
            var focused = _automation.GetFocusedElement();
            Native.GetWindowThreadProcessId(window, out uint terminal);
            // Anything else in the terminal, such as the command palette or a tab being renamed, is not a program.
            if (focused is null || focused.CurrentProcessId != terminal || focused.CurrentClassName != "TermControl") return null;
            if (consoles.Count == 1) { _processes.Refresh(); return Names(consoles[0].Client); }

            string pane = string.Join('.', (int[])focused.GetRuntimeId());
            if (_panes.TryGetValue(pane, out var known) && consoles.Contains(known)) { _processes.Refresh(); return Names(known.Client); }
            if (_unsure.Pane == pane && Environment.TickCount64 - _unsure.At < RetryMs) return _unsure.Names;
            _processes.Refresh();
            return Match(pane, Text(focused), consoles);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or TimeoutException) { return null; }
    }

    /// <summary>Everything running in a terminal now, for choosing a program in the settings.</summary>
    public static IReadOnlyList<string> Running()
    {
        var processes = new SystemProcesses();
        processes.Refresh();
        var clients = new List<uint>();
        Native.EnumWindows((h, _) =>
        {
            if (Native.ClassName(h) == WindowClass) clients.AddRange(Consoles(h).Select(c => c.Client));
            return true;
        }, 0);
        return [.. clients.SelectMany(c => ProgramFinder.Names(c, processes)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    private IReadOnlyList<string>? Match(string pane, string text, List<(nint Console, uint Client)> consoles)
    {
        var screens = ConsoleScreens.Read(consoles.Select(c => c.Client));
        var ranked = consoles.Where(c => screens.ContainsKey(c.Client))
            .Select(c => (Console: c, Score: ConsoleScreens.Similarity(text, screens[c.Client])))
            .OrderByDescending(c => c.Score).ToList();
        IReadOnlyList<string>? names = null;
        if (ranked.Count > 0 && ranked[0].Score >= MinimumMatch)
        {
            var close = ranked.Where(c => ranked[0].Score - c.Score < ClearLead).ToList();
            var candidates = close.Select(c => Names(c.Console.Client)).ToList();
            if (close.Count == 1)
            {
                if (_panes.Count > 64) _panes.Clear();
                _panes[pane] = close[0].Console;
                return candidates[0];
            }
            // Panes that look the same usually run the same thing, and then it does not matter which one it is.
            if (candidates.All(c => c.SequenceEqual(candidates[0]))) names = candidates[0];
        }
        _unsure = (pane, Environment.TickCount64, names);
        return names;
    }

    private IReadOnlyList<string> Names(uint client) => ProgramFinder.Names(client, _processes);

    private static string Text(IUIAutomationElement pane)
    {
        if (pane.GetCurrentPattern(TextPattern) is not IUIAutomationTextPattern pattern) return "";
        var ranges = pattern.GetVisibleRanges();
        return string.Join('\n', Enumerable.Range(0, ranges.Length).Select(i => ranges.GetElement(i).GetText(20000))).Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private static List<(nint Console, uint Client)> Consoles(nint window)
    {
        var found = new List<(nint, uint)>();
        for (nint h = 0; (h = FindWindowExW(0, h, "PseudoConsoleWindow", null)) != 0;)
            if (GetWindow(h, 4) == window) // owner
            {
                Native.GetWindowThreadProcessId(h, out uint client);
                found.Add((h, client));
            }
        return found;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string type, string? title);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint relation);
}
