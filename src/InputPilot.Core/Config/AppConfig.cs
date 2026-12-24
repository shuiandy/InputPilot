using System.Text.Json;
using System.Text.Json.Serialization;
using InputPilot.Core.Ime;

namespace InputPilot.Core.Config;

/// <summary>What to do in a program that has no rule.</summary>
public enum DefaultAction { RestoreLast, Keep, Chinese, English, EnglishKeyboard }

public enum IndicatorPosition { Caret, BottomCenter, Off }

/// <summary>What a global shortcut does.</summary>
public enum ShortcutAction { Chinese = 1, English, EnglishKeyboard, ToggleEnabled }

public sealed record Shortcut(ShortcutAction Action, string Keys);

/// <param name="State">Unknown means the rule does not decide the state, only the punctuation.</param>
/// <param name="EnglishPunctuation">Type English punctuation while the Chinese IME is on.</param>
public sealed record AppRule(string Process, string Name, InputState State, bool EnglishPunctuation = false);

/// <summary>Pattern is a host ("github.com", which also covers its subdomains) with an optional path prefix.</summary>
public sealed record SiteRule(string Pattern, InputState State);

/// <summary>Program is a command-line program's name without ".exe", such as "claude" or "nvim".</summary>
public sealed record TerminalRule(string Program, InputState State);

/// <summary>Immutable settings; edits replace the whole object so the engine thread always sees a consistent copy.</summary>
public sealed record AppConfig
{
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<AppRule> Apps { get; init; } = [];
    public IReadOnlyList<SiteRule> Sites { get; init; } = [];
    public IReadOnlyList<TerminalRule> Terminal { get; init; } = [];
    public DefaultAction Default { get; init; } = DefaultAction.RestoreLast;

    /// <summary>State while the browser address bar has focus; Unknown means treat it like the page.</summary>
    public InputState AddressBar { get; init; } = InputState.Unknown;

    /// <summary>When returning to a program or site with a rule, prefer the state the user last picked there.</summary>
    public bool RestoreManual { get; init; }

    public IndicatorPosition Indicator { get; init; } = IndicatorPosition.Caret;
    public IReadOnlyList<Shortcut> Shortcuts { get; init; } = [];

    public AppRule? App(string process) => Apps.FirstOrDefault(r => r.Process.Equals(process, StringComparison.OrdinalIgnoreCase));
}

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock _gate = new();
    private readonly string _path;
    private volatile AppConfig _current;

    public ConfigStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "config.json");
        _current = Load();
    }

    public event Action? Changed;
    public AppConfig Current => _current;

    /// <summary>Set INPUTPILOT_DATA to run a test instance with its own settings.</summary>
    public static string DefaultDirectory =>
        Environment.GetEnvironmentVariable("INPUTPILOT_DATA") is { Length: > 0 } custom ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputPilot");

    public void Update(Func<AppConfig, AppConfig> change)
    {
        lock (_gate)
        {
            var next = change(_current);
            if (next.Equals(_current)) return;
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
            File.Move(temp, _path, overwrite: true);
            _current = next;
        }
        Changed?.Invoke();
    }

    /// <summary>Null removes the rule, including its punctuation setting.</summary>
    public void SetAppRule(string process, string name, InputState? state) =>
        ChangeApp(process, rule => state is { } s ? (rule ?? new AppRule(process, name, s)) with { State = s } : null);

    public void SetAppPunctuation(string process, string name, bool english) => ChangeApp(process, rule =>
        !english && (rule is null || rule.State == InputState.Unknown) ? null
        : (rule ?? new AppRule(process, name, InputState.Unknown)) with { EnglishPunctuation = english });

    /// <summary>Edits in place so that a rule does not jump to the end of the list.</summary>
    private void ChangeApp(string process, Func<AppRule?, AppRule?> change) => Update(c =>
    {
        var old = c.App(process);
        var next = change(old);
        if (next == old) return c;
        return c with
        {
            Apps = old is null ? [.. c.Apps, next!]
                : next is null ? [.. c.Apps.Where(r => r != old)]
                : [.. c.Apps.Select(r => r == old ? next : r)],
        };
    });

    /// <summary>Null removes the shortcut. A combination belongs to one action, so it is taken away from any other.</summary>
    public void SetShortcut(ShortcutAction action, string? keys) => Update(c => c with
    {
        Shortcuts = [.. c.Shortcuts.Where(s => s.Action != action && (keys is null || !Same(s.Keys, keys))),
                     .. keys is not null ? new[] { new Shortcut(action, keys) } : []],
    });

    public void SetSiteRule(string pattern, InputState? state) => Update(c => c with
    {
        Sites = [.. c.Sites.Where(r => !Same(r.Pattern, pattern)),
                 .. state is { } s ? new[] { new SiteRule(pattern, s) } : []],
    });

    public void SetTerminalRule(string program, InputState? state) => Update(c =>
    {
        bool exists = c.Terminal.Any(r => Same(r.Program, program));
        return c with
        {
            Terminal = state is not { } s ? [.. c.Terminal.Where(r => !Same(r.Program, program))]
                : exists ? [.. c.Terminal.Select(r => Same(r.Program, program) ? r with { State = s } : r)]
                : [.. c.Terminal, new TerminalRule(program, s)],
        };
    });

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private AppConfig Load()
    {
        if (!File.Exists(_path)) return new AppConfig();
        try
        {
            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(_path), Json) ?? new AppConfig();
            return config with { Apps = config.Apps ?? [], Sites = config.Sites ?? [], Terminal = config.Terminal ?? [], Shortcuts = config.Shortcuts ?? [] };
        }
        catch (JsonException)
        {
            // Keep the unreadable file so a typo in a hand edit does not cost the user their rules.
            File.Copy(_path, _path + ".bad", overwrite: true);
            return new AppConfig();
        }
    }
}
