using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace InputPilot.Core.Browser;

public readonly record struct BrowserLocation(string? Site, bool AddressBarFocused);

/// <summary>
/// Reads the address bar through UI Automation. It never walks into the page itself, so browsers do not
/// have to build the accessibility tree for web content. Use from a single background thread.
/// </summary>
public sealed class AddressBarReader
{
    private const int EditControl = 50004, DocumentControl = 50030, ComboBoxControl = 50003;
    private const int ValuePattern = 10002, ControlTypeProperty = 30003, AutomationIdProperty = 30011;
    private const int MaxNodes = 600;

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "opera.exe", "comet.exe", "arc.exe", "dia.exe",
        "chromium.exe", "thorium.exe", "firefox.exe", "zen.exe", "librewolf.exe", "waterfox.exe", "floorp.exe",
    };

    private readonly CUIAutomation8 _automation = new();
    private readonly Dictionary<nint, (IUIAutomationElement Bar, string? Site)> _bars = [];

    public static bool IsBrowser(string process) => Browsers.Contains(process);

    public BrowserLocation Read(nint window)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                bool known = _bars.TryGetValue(window, out var entry);
                if (!known)
                {
                    if (FindBar(window) is not { } found) return default;
                    if (_bars.Count > 32) _bars.Clear();
                    entry = (found, null);
                }
                // While the bar has focus its text is whatever is being typed, so keep the last location,
                // also when there was none, as on a new tab.
                bool focused = entry.Bar.CurrentHasKeyboardFocus != 0;
                string? site = focused && known ? entry.Site : SiteMatcher.Normalize(Value(entry.Bar), query: true);
                _bars[window] = (entry.Bar, site);
                return new BrowserLocation(site, focused);
            }
            catch (Exception e) when (e is COMException or InvalidCastException or TimeoutException)
            {
                _bars.Remove(window); // the element died, e.g. the window rebuilt its toolbar
            }
        }
        return default;
    }

    private static string? Value(IUIAutomationElement element) =>
        (element.GetCurrentPattern(ValuePattern) as IUIAutomationValuePattern)?.CurrentValue;

    private IUIAutomationElement? FindBar(nint window)
    {
        var cache = _automation.CreateCacheRequest();
        cache.AddProperty(ControlTypeProperty);
        cache.AddProperty(AutomationIdProperty);
        var walker = _automation.ControlViewWalker;
        var queue = new Queue<IUIAutomationElement>();
        queue.Enqueue(_automation.ElementFromHandleBuildCache(window, cache));
        for (int visited = 0; queue.Count > 0 && visited < MaxNodes; visited++)
        {
            var element = queue.Dequeue();
            int type = element.CachedControlType;
            if (type == DocumentControl) continue;
            if (type is EditControl or ComboBoxControl && element.GetCurrentPattern(ValuePattern) is not null
                && (type == EditControl || element.CachedAutomationId == "urlbar-input")) return element;
            for (var child = walker.GetFirstChildElementBuildCache(element, cache); child is not null;
                 child = walker.GetNextSiblingElementBuildCache(child, cache))
                queue.Enqueue(child);
        }
        return null;
    }
}
