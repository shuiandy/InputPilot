using InputPilot.Core.Browser;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;
using InputPilot.Core.Terminal;

namespace InputPilot.Core.Engine;

/// <param name="Programs">In a terminal, the names of the running program, one per line, most specific first.</param>
/// <summary>Where the user is typing. Key identifies the place for rules and memory; Window tells instances apart.</summary>
public sealed record InputContext(nint Window, string Process, string? ProcessPath, string? Site, bool AddressBar, string Programs = "")
{
    /// <summary>The part of the context that decides the state; a change here means "entered a new place".</summary>
    public string Key(AppConfig config)
    {
        if (AddressBar && config.AddressBar != InputState.Unknown) return "bar:" + Process;
        return SiteMatcher.Match(config.Sites, Site) is { } rule ? "site:" + rule.Pattern
            : TerminalRule(config) is { } terminal ? "term:" + terminal.Program : "app:" + Process;
    }

    public InputState? Rule(AppConfig config)
    {
        if (AddressBar && config.AddressBar != InputState.Unknown) return config.AddressBar;
        if (SiteMatcher.Match(config.Sites, Site) is { } site) return site.State;
        if (TerminalRule(config) is { } terminal) return terminal.State;
        return config.App(Process)?.State is { } state and not InputState.Unknown ? state : null;
    }

    private TerminalRule? TerminalRule(AppConfig config) =>
        Programs.Length == 0 || config.Terminal.Count == 0 ? null
        : Programs.Split('\n').Select(name => config.Terminal.FirstOrDefault(r => r.Enabled && r.Program.Equals(name, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(r => r is not null);
}

public sealed class ContextResolver(AddressBarReader? browser, TerminalReader? terminal = null)
{
    // Shell surfaces that take the foreground briefly; passing through them is not "entering a program".
    private static readonly HashSet<string> Transient = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "ForegroundStaging",
        "MultitaskingViewFrame", "TaskSwitcherWnd", "Progman", "WorkerW", "#32768", "tooltips_class32",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland",
    };

    private readonly uint _self = (uint)Environment.ProcessId;

    /// <summary>Null means "not a place to type in": keep the previous context.</summary>
    public InputContext? Resolve(nint window, bool lookInTerminal = false)
    {
        if (window == 0 || Transient.Contains(Native.ClassName(window))) return null;
        Native.GetWindowThreadProcessId(window, out uint pid);
        string? path = Native.ProcessPath(pid);
        if (path is not null && Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            Native.GetWindowThreadProcessId(ImeController.FocusTarget(window), out uint inner);
            if (inner != 0 && inner != pid) (pid, path) = (inner, Native.ProcessPath(inner));
        }
        if (pid == _self || path is null) return null;
        string process = Path.GetFileName(path);
        var location = browser is not null && AddressBarReader.IsBrowser(process) ? browser.Read(window) : default;
        string programs = lookInTerminal && terminal?.Read(window) is { } names ? string.Join('\n', names) : "";
        return new InputContext(window, process, path, location.Site, location.AddressBarFocused, programs);
    }
}
