using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using InputPilot.Core.Admin;
using InputPilot.Core.Browser;
using InputPilot.Core.Ime;
using InputPilot.Core.Input;

namespace InputPilot.Core.Config;

/// <summary>What to do in a program that has no rule.</summary>
public enum DefaultAction { RestoreLast, Keep, Chinese, English, EnglishKeyboard, Other }

public enum IndicatorPosition { Caret, BottomCenter, Off, Mouse, WindowTop, WindowCenter, ScreenTopRight, ScreenBottomRight }

public enum IndicatorSize { Small, Medium, Large }

/// <param name="Color">The background, "#RRGGBB".</param>
/// <param name="TextColor">Null means black or white, whichever can be read.</param>
public sealed record StateColor(InputState State, string Color, string? TextColor = null);

/// <summary>As in <see cref="StateColor"/>, for all states.</summary>
public sealed record ColorPair(string Color, string? TextColor = null);

/// <summary>The user's own text on the indicator, in place of the usual one.</summary>
public sealed record StateText(InputState State, string Text);

/// <summary>Regex is matched against "host/path?query".</summary>
public enum SiteRuleKind { WithSubdomains, ExactHost, Regex }

/// <summary>What a global shortcut does. Switching to a state has that state's number, also for other keyboards.</summary>
public enum ShortcutAction { Chinese = 1, English, EnglishKeyboard, ToggleEnabled, Cycle }

/// <param name="Keys">A <see cref="KeyCombo"/> or a <see cref="ModifierTap"/>.</param>
public sealed record Shortcut(ShortcutAction Action, string Keys);

/// <param name="State">Unknown means the rule does not decide the state, only the punctuation.</param>
/// <param name="EnglishPunctuation">Type English punctuation while the Chinese IME is on.</param>
public sealed record AppRule(string Process, string Name, InputState State, bool EnglishPunctuation = false, bool HideIndicator = false);

/// <summary>Pattern is a host ("github.com", which also covers its subdomains) with an optional path prefix.</summary>
public sealed record SiteRule(string Pattern, InputState State, SiteRuleKind Kind = SiteRuleKind.WithSubdomains, bool Enabled = true)
{
    // Regex escapes such as \d and \D must keep their case, even for case-insensitive matching.
    [JsonIgnore] public string Key => KeyFor(Pattern, Kind);
    internal static string KeyFor(string pattern, SiteRuleKind kind) =>
        $"site:{kind}:" + (kind == SiteRuleKind.Regex ? pattern : pattern.ToUpperInvariant());
}

/// <summary>Program is a command-line program's name without ".exe", such as "claude" or "nvim".</summary>
public sealed record TerminalRule(string Program, InputState State, bool Enabled = true);

/// <summary>Immutable settings; edits replace the whole object so the engine thread always sees a consistent copy.</summary>
public sealed record AppConfig
{
    public bool Enabled { get; init; } = true;

    /// <summary>The language of the interface, such as "en"; empty follows Windows.</summary>
    public string Language { get; init; } = "";
    public IReadOnlyList<AppRule> Apps { get; init; } = [];
    public IReadOnlyList<SiteRule> Sites { get; init; } = [];
    public IReadOnlyList<TerminalRule> Terminal { get; init; } = [];
    public DefaultAction Default { get; init; } = DefaultAction.RestoreLast;

    /// <summary>The state for <see cref="DefaultAction.Other"/>: another keyboard or a certain input method.</summary>
    public InputState DefaultOther { get; init; }

    /// <summary>The fixed state for programs without a rule, or null when there is none.</summary>
    [JsonIgnore]
    public InputState? DefaultState => Default switch
    {
        DefaultAction.Chinese => InputState.Chinese,
        DefaultAction.English => InputState.English,
        DefaultAction.EnglishKeyboard => InputState.EnglishKeyboard,
        DefaultAction.Other when DefaultOther != InputState.Unknown => DefaultOther,
        _ => null,
    };

    public AppConfig WithDefaultState(InputState state) => state switch
    {
        InputState.Chinese => this with { Default = DefaultAction.Chinese },
        InputState.English => this with { Default = DefaultAction.English },
        InputState.EnglishKeyboard => this with { Default = DefaultAction.EnglishKeyboard },
        _ => this with { Default = DefaultAction.Other, DefaultOther = state },
    };

    /// <summary>State while the browser address bar has focus; Unknown means treat it like the page.</summary>
    public InputState AddressBar { get; init; } = InputState.Unknown;

    /// <summary>When returning to a program or site with a rule, prefer the state the user last picked there.</summary>
    public bool RestoreManual { get; init; }

    /// <summary>Look for new versions and install them while nobody uses the PC.</summary>
    public bool AutoUpdate { get; init; } = true;

    public IndicatorPosition Indicator { get; init; } = IndicatorPosition.Caret;
    public IndicatorSize IndicatorSize { get; init; } = IndicatorSize.Medium;
    public IndicatorContent IndicatorContent { get; init; } = IndicatorContent.Short;

    /// <summary>Also show the input method's icon. It is the same in both modes, so it never replaces the text.</summary>
    public bool IndicatorIcon { get; init; }

    /// <summary>Show the icon in the color of the text instead of its own colors.</summary>
    public bool IndicatorIconTinted { get; init; }
    public IndicatorScheme IndicatorScheme { get; init; } = IndicatorScheme.Colorful;
    public ColorPair? IndicatorCustom { get; init; }
    public IReadOnlyList<StateColor> IndicatorColors { get; init; } = [];
    public IReadOnlyList<StateText> IndicatorTexts { get; init; } = [];

    /// <summary>Keep the indicator on screen instead of showing it only after a change.</summary>
    public bool IndicatorAlways { get; init; }
    public bool ShowCapsLock { get; init; } = true;

    /// <summary>What the cycle shortcut goes through.</summary>
    public IReadOnlyList<InputState> Cycle { get; init; } = [InputState.Chinese, InputState.English];
    public IReadOnlyList<Shortcut> Shortcuts { get; init; } = [];

    public AppRule? App(string process) => Apps.FirstOrDefault(r => r.Process.Equals(process, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What was wrong with the settings file at startup.</summary>
/// <param name="Skipped">Items left out, such as "Apps[1]"; empty when the whole file could not be read.</param>
public sealed record LoadProblem(IReadOnlyList<string> Skipped);

public sealed partial class ConfigStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new InputStateConverter(), new ShortcutActionConverter(), new JsonStringEnumConverter() },
    };

    private readonly Lock _gate = new();
    private readonly string _path;
    private volatile AppConfig _current;

    public ConfigStore(string directory)
    {
        UserFiles.Run(() => Directory.CreateDirectory(directory));
        _path = Path.Combine(directory, "config.json");
        _current = UserFiles.Run(Load);
    }

    public event Action? Changed;

    /// <summary>Null when the settings file was fine. The original is kept as config.json.bad otherwise.</summary>
    public LoadProblem? Problem { get; private set; }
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
            UserFiles.Run(() =>
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
                File.Move(temp, _path, overwrite: true);
            });
            _current = next;
            Problem = null;
        }
        Changed?.Invoke();
    }

    /// <summary>Null removes the rule, including its other settings.</summary>
    public void SetAppRule(string process, string name, InputState? state) =>
        ChangeApp(process, rule => state is { } s ? OrNothing((rule ?? new AppRule(process, name, s)) with { State = s }) : null);

    public void SetAppPunctuation(string process, string name, bool english) =>
        ChangeApp(process, rule => OrNothing((rule ?? new AppRule(process, name, InputState.Unknown)) with { EnglishPunctuation = english }));

    public void SetAppIndicator(string process, string name, bool hide) =>
        ChangeApp(process, rule => OrNothing((rule ?? new AppRule(process, name, InputState.Unknown)) with { HideIndicator = hide }));

    /// <summary>Uses these colors for all states, except those with colors of their own.</summary>
    public void SetIndicatorCustom(BadgeColors colors) => Update(c => c with
    {
        IndicatorScheme = IndicatorScheme.Custom,
        IndicatorCustom = new ColorPair(IndicatorPalette.Hex(colors.Back), IndicatorPalette.Hex(colors.Text)),
    });

    /// <summary>Null goes back to the color scheme, also where the colors were chosen for the language as a whole.</summary>
    public void SetIndicatorColors(InputState state, BadgeColors? colors) => Update(c => c with
    {
        IndicatorColors = colors is { } own
            ? [.. c.IndicatorColors.Where(x => x.State != state), new StateColor(state, IndicatorPalette.Hex(own.Back), IndicatorPalette.Hex(own.Text))]
            : [.. c.IndicatorColors.Where(x => !state.Scopes().Contains(x.State))],
    });

    /// <summary>Nothing goes back to the usual text, also where the text was chosen for the language as a whole.</summary>
    public void SetIndicatorText(InputState state, string? text) => Update(c => c with
    {
        IndicatorTexts = !string.IsNullOrWhiteSpace(text)
            ? [.. c.IndicatorTexts.Where(x => x.State != state), new StateText(state, text.Trim())]
            : [.. c.IndicatorTexts.Where(x => !state.Scopes().Contains(x.State))],
    });

    private static AppRule? OrNothing(AppRule rule) => rule is { State: InputState.Unknown, EnglishPunctuation: false, HideIndicator: false } ? null : rule;

    private void ChangeApp(string process, Func<AppRule?, AppRule?> change) =>
        Update(c => c with { Apps = Edit(c.Apps, r => Same(r.Process, process), change) });

    /// <summary>Null removes the shortcut. Keys belong to one action, so they are taken away from any other.</summary>
    public void SetShortcut(ShortcutAction action, string? keys) => Update(c => c with
    {
        Shortcuts = [.. c.Shortcuts.Where(s => s.Action != action && (keys is null || !ModifierTap.Conflict(s.Keys, keys))),
                     .. keys is not null ? new[] { new Shortcut(action, keys) } : []],
    });

    /// <summary>Null removes the rule. A rule keeps its place and its other settings when the state changes.</summary>
    public void SetSiteRule(string pattern, InputState? state, SiteRuleKind kind = SiteRuleKind.WithSubdomains, bool enable = false) => ChangeSite(pattern, kind, rule =>
        state is not { } s ? null : (rule ?? new SiteRule(pattern, s, kind)) with { State = s, Enabled = enable || (rule?.Enabled ?? true) });

    public void SetSiteEnabled(string pattern, bool enabled, SiteRuleKind kind) =>
        ChangeSite(pattern, kind, rule => rule is null ? null : rule with { Enabled = enabled });

    private void ChangeSite(string pattern, SiteRuleKind kind, Func<SiteRule?, SiteRule?> change)
    {
        string key = SiteRule.KeyFor(pattern, kind);
        Update(c => c with { Sites = Edit(c.Sites, r => r.Key == key, change) });
    }

    public void SetTerminalRule(string program, InputState? state, bool enable = false) => ChangeTerminal(program, rule =>
        state is not { } s ? null : (rule ?? new TerminalRule(program, s)) with { State = s, Enabled = enable || (rule?.Enabled ?? true) });

    public void SetTerminalEnabled(string program, bool enabled) => ChangeTerminal(program, rule => rule is null ? null : rule with { Enabled = enabled });

    private void ChangeTerminal(string program, Func<TerminalRule?, TerminalRule?> change) =>
        Update(c => c with { Terminal = Edit(c.Terminal, r => Same(r.Program, program), change) });

    /// <summary>Changes, adds or removes one item without moving the others.</summary>
    private static IReadOnlyList<T> Edit<T>(IReadOnlyList<T> list, Func<T, bool> isIt, Func<T?, T?> change) where T : class
    {
        var old = list.FirstOrDefault(isIt);
        var next = change(old);
        if (next == old) return list;
        return old is null ? [.. list, next!] : next is null ? [.. list.Where(r => r != old)] : [.. list.Select(r => r == old ? next : r)];
    }

    public void Export(string path) => UserFiles.Run(() => File.WriteAllText(path, JsonSerializer.Serialize(_current, Json)));

    /// <summary>Replaces all settings with those in the file. False when the file is not an InputPilot settings file.</summary>
    public bool Import(string path) => Import(path, out _);

    public bool Import(string path, out string? invalidField)
    {
        invalidField = null;
        AppConfig? imported;
        try { imported = Parse(UserFiles.Run(() => File.ReadAllText(path)), importing: true); }
        catch (JsonException e)
        {
            invalidField = e.Path;
            return false;
        }
        Update(_ =>
        {
            UserFiles.Run(() => { if (File.Exists(_path)) File.Copy(_path, _path + ".before-import", overwrite: true); });
            return imported;
        });
        return true;
    }

    private static AppConfig Parse(string text, bool importing = false)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        // Older local files can omit defaults. Imports must identify themselves before replacing any rules.
        if (importing)
            foreach (string name in new[] { nameof(AppConfig.Apps), nameof(AppConfig.Sites) })
                Require(root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array, name);

        var c = root.Deserialize<AppConfig>(Json) ?? throw new JsonException();
        Require(Enum.IsDefined(c.Default) && (c.Default != DefaultAction.Other || c.DefaultOther != InputState.Unknown), nameof(c.Default));
        Require(Enum.IsDefined(c.Indicator), nameof(c.Indicator));
        Require(Enum.IsDefined(c.IndicatorSize), nameof(c.IndicatorSize));
        Require(Enum.IsDefined(c.IndicatorScheme), nameof(c.IndicatorScheme));
        Require(Enum.IsDefined(c.IndicatorContent), nameof(c.IndicatorContent));
        Check(c.Apps, nameof(c.Apps), r => !string.IsNullOrWhiteSpace(r.Process) && r.Name is not null);
        Check(c.Sites, nameof(c.Sites), r => !string.IsNullOrWhiteSpace(r.Pattern) && Enum.IsDefined(r.Kind)
            && r.State != InputState.Unknown && (r.Kind != SiteRuleKind.Regex || SiteMatcher.IsValidRegex(r.Pattern)));
        Check(c.Terminal, nameof(c.Terminal), r => !string.IsNullOrWhiteSpace(r.Program) && r.State != InputState.Unknown);
        Check(c.Shortcuts, nameof(c.Shortcuts), r => r.Action != 0 && (KeyCombo.Parse(r.Keys) != null || ModifierTap.Parse(r.Keys) != null));
        Check(c.IndicatorTexts, nameof(c.IndicatorTexts), r => r.State != InputState.Unknown && !string.IsNullOrWhiteSpace(r.Text) && r.Text.Length <= 24);
        Check(c.IndicatorColors, nameof(c.IndicatorColors), r => r.State != InputState.Unknown && r.Color != null);
        Require(!c.Cycle.Contains(InputState.Unknown), nameof(c.Cycle));
        return c;

        static void Check<T>(IReadOnlyList<T> list, string name, Func<T, bool> valid)
        {
            for (int i = 0; i < list.Count; i++)
                Require(list[i] is not null && valid(list[i]), $"{name}[{i}]");
        }

        static void Require(bool valid, string field)
        {
            if (!valid) throw new JsonException("Invalid setting", "$." + field, null, null);
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private AppConfig Load()
    {
        if (!File.Exists(_path)) return new AppConfig();
        string text = File.ReadAllText(_path);
        try { return Parse(text); }
        catch (JsonException)
        {
            // Keep the original so a typo in a hand edit does not cost the user their rules.
            File.Copy(_path, _path + ".bad", overwrite: true);
            var (config, skipped) = Salvage(text);
            Problem = new LoadProblem(skipped);
            return config;
        }
    }

    /// <summary>Leaves out one invalid list item or setting after another until the rest is valid.</summary>
    private static (AppConfig Config, IReadOnlyList<string> Skipped) Salvage(string text)
    {
        var skipped = new List<string>();
        var places = new Dictionary<string, List<int>>(); // where the remaining items were in the file
        try
        {
            if (JsonNode.Parse(text) is not JsonObject root) return (new AppConfig(), []);
            while (true)
            {
                try { return (Parse(root.ToJsonString()), skipped); }
                catch (JsonException e)
                {
                    var at = InvalidItem().Match(e.Path ?? "");
                    string name = at.Groups["name"].Value;
                    if (!at.Success || !root.ContainsKey(name)) return (new AppConfig(), []);
                    if (at.Groups["index"].Success && root[name] is JsonArray list && int.Parse(at.Groups["index"].Value) is var i && i < list.Count)
                    {
                        if (!places.TryGetValue(name, out var place)) places[name] = place = [.. Enumerable.Range(0, list.Count)];
                        skipped.Add($"{name}[{place[i]}]");
                        place.RemoveAt(i);
                        list.RemoveAt(i);
                    }
                    else
                    {
                        skipped.Add(name);
                        root.Remove(name);
                    }
                }
            }
        }
        // Not JSON at all, or the same setting twice.
        catch (Exception e) when (e is JsonException or ArgumentException) { return (new AppConfig(), []); }
    }

    [GeneratedRegex(@"^\$\.(?<name>\w+)(\[(?<index>\d+)\])?")] private static partial Regex InvalidItem();
}
