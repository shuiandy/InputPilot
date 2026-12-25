using System.Drawing;
using InputPilot.Core.Browser;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Input;
using InputPilot.Core.Interop;
using InputPilot.Core.Terminal;

namespace InputPilot.Core.Tests;

public class ImeSnapshotTests
{
    private const nint Zh = 0x08040804, En = 0x04091009;

    [Theory]
    [InlineData(ImeKind.WeChat, true, 1, InputState.Chinese)]
    [InlineData(ImeKind.WeChat, true, 0, InputState.Chinese)] // seen on a real machine right after a layout switch
    [InlineData(ImeKind.WeChat, false, 1, InputState.English)]
    [InlineData(ImeKind.MicrosoftPinyin, true, 0x401, InputState.Chinese)]
    [InlineData(ImeKind.MicrosoftPinyin, true, 0x400, InputState.English)]
    [InlineData(ImeKind.Other, false, 1, InputState.English)]
    [InlineData(ImeKind.Sogou, true, 0, InputState.Chinese)] // after a switch from another keyboard
    [InlineData(ImeKind.Sogou, false, 0, InputState.English)]
    [InlineData(ImeKind.Weasel, false, 0x601, InputState.Chinese)] // each change of the open status flips its mode
    [InlineData(ImeKind.Weasel, true, 0x600, InputState.English)]
    [InlineData(ImeKind.Baidu, true, 0x401, InputState.Chinese)]
    [InlineData(ImeKind.Baidu, true, 0, InputState.English)] // after its own Shift
    [InlineData(ImeKind.Baidu, false, 0x401, InputState.English)]
    [InlineData(ImeKind.Doubao, true, 1, InputState.Chinese)]
    [InlineData(ImeKind.Doubao, true, 0, InputState.English)] // after its own Shift
    [InlineData(ImeKind.Doubao, false, 1, InputState.English)]
    public void Reads_the_signal_each_ime_uses(ImeKind kind, bool open, int mode, InputState expected) =>
        Assert.Equal(expected, new ImeSnapshot(Zh, open, mode, kind).State);

    [Theory]
    [InlineData("170462E1-875A-4DC4-A37D-EB3CEFDE9FEF", ImeKind.Baidu)]
    [InlineData("9D2B2E2B-3C93-4D2F-9D35-6EEB85F0D2B0", ImeKind.Doubao)]
    [InlineData("A3F4CDED-B1E9-41EE-9CA6-7B4D0DE6CB0A", ImeKind.Weasel)]
    [InlineData("00000000-0000-0000-0000-000000000001", ImeKind.Other)]
    public void Recognizes_input_methods(string clsid, ImeKind expected) => Assert.Equal(expected, ChineseIme.Classify(new Guid(clsid)));

    [Fact]
    public void English_layout_wins_over_leftover_ime_values() =>
        Assert.Equal(InputState.EnglishKeyboard, new ImeSnapshot(En, true, 1, ImeKind.WeChat).State);

    [Fact]
    public void No_answer_is_unknown() =>
        Assert.Equal(InputState.Unknown, new ImeSnapshot(Zh, null, null, ImeKind.WeChat).State);
}

public class SiteMatcherTests
{
    [Theory]
    [InlineData("github.com/someone", "github.com/someone")]
    [InlineData("https://GitHub.com/", "github.com")]
    [InlineData("http://localhost:3000/a", "localhost/a")]
    [InlineData("how to cook rice", null)]
    [InlineData("rice", null)]
    [InlineData("chrome://settings", null)]
    [InlineData("file:///C:/a.html", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalizes_addresses(string? input, string? expected) => Assert.Equal(expected, SiteMatcher.Normalize(input));

    private static readonly SiteRule[] Rules =
    [
        new("google.com", InputState.English),
        new("docs.google.com", InputState.Chinese),
        new("docs.google.com/spreadsheets", InputState.EnglishKeyboard),
    ];

    [Theory]
    [InlineData("google.com", InputState.English)]
    [InlineData("mail.google.com/x", InputState.English)]
    [InlineData("docs.google.com/document/1", InputState.Chinese)]
    [InlineData("docs.google.com/spreadsheets/d/1", InputState.EnglishKeyboard)]
    [InlineData("docs.google.com/spreadsheetsfoo", InputState.Chinese)]
    public void Most_specific_rule_wins(string site, InputState expected) =>
        Assert.Equal(expected, SiteMatcher.Match(Rules, site)?.State);

    [Theory]
    [InlineData("notgoogle.com")]
    [InlineData("google.com.evil.example")]
    [InlineData(null)]
    public void Lookalike_hosts_do_not_match(string? site) => Assert.Null(SiteMatcher.Match(Rules, site));

    [Fact]
    public void Pasted_wildcards_and_urls_become_patterns()
    {
        Assert.Equal("example.com", SiteMatcher.NormalizePattern("*.example.com"));
        Assert.Equal("example.com/a", SiteMatcher.NormalizePattern("https://example.com/a?b=1"));
    }
}

public class SwitchPolicyTests
{
    private static readonly AppConfig Config = new()
    {
        Apps = [new("code.exe", "Code", InputState.English), new("chrome.exe", "Chrome", InputState.Chinese)],
        Sites = [new("github.com", InputState.English)],
    };

    private static InputContext App(string process, nint window = 1, string? site = null, bool bar = false) =>
        new(window, process, null, site, bar);

    [Fact]
    public void Manual_choice_is_left_alone_until_reentry()
    {
        var policy = new SwitchPolicy();
        Assert.Equal(InputState.English, policy.Enter(App("Code.exe"), Config, 0));
        Assert.Null(policy.Observe(InputState.English, 100));
        Assert.Null(policy.Observe(InputState.Chinese, 5000));
        Assert.False(policy.IsNewPlace(App("Code.exe"), Config));
        Assert.True(policy.IsNewPlace(App("wechat.exe", 2), Config));
        policy.Enter(App("wechat.exe", 2), Config, 6000);
        Assert.Equal(InputState.English, policy.Enter(App("Code.exe"), Config, 7000));
    }

    [Fact]
    public void Restore_manual_prefers_the_users_last_choice()
    {
        var config = Config with { RestoreManual = true };
        var policy = new SwitchPolicy();
        policy.Enter(App("code.exe"), config, 0);
        policy.Observe(InputState.Chinese, 5000);
        Assert.Equal(InputState.Chinese, policy.Enter(App("code.exe"), config, 9000));
    }

    [Fact]
    public void Drift_while_settling_is_corrected_and_not_remembered()
    {
        var config = Config with { RestoreManual = true };
        var policy = new SwitchPolicy();
        policy.Enter(App("code.exe"), config, 0);
        Assert.Equal(InputState.English, policy.Observe(InputState.Chinese, 200));
        Assert.Equal(InputState.English, policy.Enter(App("code.exe"), config, 300));
    }

    [Fact]
    public void Programs_without_a_rule_get_their_last_state_back()
    {
        var policy = new SwitchPolicy();
        Assert.Null(policy.Enter(App("notes.exe"), Config, 0));
        policy.Observe(InputState.Chinese, 10);
        policy.Enter(App("code.exe", 2), Config, 1000);
        Assert.Equal(InputState.Chinese, policy.Enter(App("notes.exe"), Config, 2000));
        Assert.Null(policy.Enter(App("notes.exe"), Config with { Default = DefaultAction.Keep }, 3000));
    }

    [Fact]
    public void Browsing_within_a_rule_is_one_place_but_crossing_it_is_not()
    {
        var policy = new SwitchPolicy();
        Assert.Equal(InputState.English, policy.Enter(App("chrome.exe", 1, "github.com/a"), Config, 0));
        Assert.False(policy.IsNewPlace(App("chrome.exe", 1, "github.com/b"), Config));
        Assert.True(policy.IsNewPlace(App("chrome.exe", 1, "zhihu.com"), Config));
        Assert.Equal(InputState.Chinese, policy.Enter(App("chrome.exe", 1, "zhihu.com"), Config, 1000));
        Assert.False(policy.IsNewPlace(App("chrome.exe", 1, "bilibili.com"), Config));
    }

    [Fact]
    public void Address_bar_is_its_own_place_only_when_configured()
    {
        var policy = new SwitchPolicy();
        policy.Enter(App("chrome.exe", 1, "zhihu.com"), Config, 0);
        Assert.False(policy.IsNewPlace(App("chrome.exe", 1, "zhihu.com", bar: true), Config));
        var config = Config with { AddressBar = InputState.English };
        Assert.Equal(InputState.English, policy.Enter(App("chrome.exe", 1, "zhihu.com", bar: true), config, 0));
    }
}

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inputpilot-test").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Rules_survive_a_restart_and_replace_by_name()
    {
        var store = new ConfigStore(_dir);
        store.SetAppRule("Code.exe", "VS Code", InputState.English);
        store.SetAppRule("code.exe", "VS Code", InputState.Chinese);
        store.SetSiteRule("github.com", InputState.English);
        var again = new ConfigStore(_dir).Current;
        Assert.Equal(InputState.Chinese, Assert.Single(again.Apps).State);
        Assert.Equal("github.com", Assert.Single(again.Sites).Pattern);
        store.SetAppRule("CODE.EXE", "", null);
        Assert.Empty(new ConfigStore(_dir).Current.Apps);
    }

    [Fact]
    public void A_broken_file_is_kept_aside()
    {
        File.WriteAllText(Path.Combine(_dir, "config.json"), "{ nope");
        Assert.True(new ConfigStore(_dir).Current.Enabled);
        Assert.Equal("{ nope", File.ReadAllText(Path.Combine(_dir, "config.json.bad")));
    }
}

public class PunctuationTrackerTests
{
    private const int Comma = 0xBC, Slash = 0xBF, Quote = 0xDE, Minus = 0xBD, Space = 0x20, Right = 0x27, Back = 0x08;
    private readonly PunctuationTracker _tracker = new();
    private long _now = 1000;

    /// <summary>Presses a key; the time since the previous one decides whether the candidate window is trusted.</summary>
    private KeyDecision Press(int vk, bool shift = false, bool candidates = false, bool other = false, int after = 30) =>
        _tracker.KeyDown(vk, shift, other, false, candidates, _now += after);

    private void Type(string letters, bool candidates = false) { foreach (char c in letters) Press(c, candidates: candidates); }

    [Fact]
    public void Replaces_punctuation_and_shifted_digits()
    {
        Assert.Equal(new KeyDecision(',', false), Press(Comma));
        Assert.Equal(new KeyDecision('?', false), Press(Slash, shift: true));
        Assert.Equal(new KeyDecision('_', false), Press(Minus, shift: true));
        Assert.Equal(new KeyDecision('(', false), Press('9', shift: true));
        Assert.Equal(KeyDecision.Pass, Press('9'));
        Assert.Equal(KeyDecision.Pass, Press(Minus));
    }

    [Fact]
    public void Leaves_program_shortcuts_alone() => Assert.Equal(KeyDecision.Pass, Press(Comma, other: true));

    [Fact]
    public void Commits_pinyin_before_the_window_has_appeared()
    {
        Type("NI");
        Assert.Equal(new KeyDecision(',', true), Press(Comma));
        Assert.Equal(new KeyDecision(',', false), Press(Comma));
    }

    [Fact]
    public void Does_not_add_a_space_after_a_commit_while_the_window_is_closing()
    {
        Type("NI", candidates: true);
        Press(Space, candidates: true);
        Assert.Equal(new KeyDecision(',', false), Press(Comma, candidates: true));
    }

    [Fact]
    public void Trusts_the_window_after_a_pause()
    {
        Type("NI", candidates: true);
        Press('1', candidates: true); // picked part of it, the rest is still being composed
        Assert.Equal(new KeyDecision(',', true), Press(Comma, candidates: true, after: 500));
        Type("NI", candidates: true); // then committed with the mouse
        Assert.Equal(new KeyDecision(',', false), Press(Comma, after: 500));
    }

    [Fact]
    public void A_message_in_the_candidate_window_is_not_pinyin()
    {
        _tracker.WindowShowsTips = true;
        Assert.Equal(new KeyDecision(',', false), Press(Comma, candidates: true, after: 500));
        Type("NI", candidates: true);
        Press('1', candidates: true);
        Assert.Equal(new KeyDecision(',', true), Press(Comma, candidates: true, after: 500));
        Assert.Equal(new KeyDecision(',', false), Press(Comma, after: 500)); // committed, window gone
        Assert.Equal(new KeyDecision(',', false), Press(Comma, candidates: true, after: 500)); // another message
    }

    [Fact]
    public void Deleted_pinyin_needs_no_commit()
    {
        Type("N");
        Press(Back);
        Assert.Equal(new KeyDecision(',', false), Press(Comma));
    }

    [Fact]
    public void Leaves_the_syllable_separator_to_the_ime()
    {
        Type("XI");
        Assert.Equal(KeyDecision.Pass, Press(Quote));
        Type("AN");
        Assert.Equal(new KeyDecision(',', true), Press(Comma));
    }

    [Fact]
    public void Leaves_punctuation_alone_when_another_candidate_may_be_highlighted()
    {
        Type("NIHAO", candidates: true);
        Press(Right, candidates: true);
        Assert.Equal(KeyDecision.Pass, Press(Comma, candidates: true));
        Assert.Equal(new KeyDecision(',', false), Press(Comma));
    }
}

public class ShortcutTests
{
    [Theory]
    [InlineData("Ctrl+Alt+1", "Ctrl+Alt+1")]
    [InlineData("shift + ctrl + space", "Ctrl+Shift+Space")]
    [InlineData("Alt+Shift+F12", "Alt+Shift+F12")]
    [InlineData("Ctrl+C", null)]
    [InlineData("Ctrl+Alt+Nope", null)]
    [InlineData("Ctrl+Alt+", null)]
    [InlineData("", null)]
    public void Parses_and_normalizes(string text, string? expected) => Assert.Equal(expected, KeyCombo.Parse(text)?.ToString());

    [Fact]
    public void Rules_keep_punctuation_and_order_when_edited()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        var store = new ConfigStore(dir);
        store.SetAppPunctuation("a.exe", "A", true);
        store.SetAppRule("b.exe", "B", InputState.English);
        store.SetAppRule("A.exe", "A", InputState.Chinese);
        store.SetShortcut(ShortcutAction.Chinese, "Ctrl+Alt+1");
        store.SetShortcut(ShortcutAction.English, "Ctrl+Alt+1");
        var loaded = new ConfigStore(dir).Current;
        Assert.Equal(new AppRule("a.exe", "A", InputState.Chinese, true), loaded.Apps[0]);
        Assert.Equal([new Shortcut(ShortcutAction.English, "Ctrl+Alt+1")], loaded.Shortcuts);
        store.SetAppRule("a.exe", "A", InputState.Unknown);
        Assert.Null(new InputContext(1, "a.exe", null, null, false).Rule(store.Current));
        store.SetAppPunctuation("a.exe", "A", false);
        Assert.Equal("b.exe", Assert.Single(store.Current.Apps).Process);
    }

    [Fact]
    public void Shortcut_choice_survives_settling()
    {
        var policy = new SwitchPolicy();
        var config = new AppConfig { Apps = [new AppRule("a.exe", "A", InputState.English)] };
        policy.Enter(new InputContext(1, "a.exe", null, null, false), config, 0);
        policy.Choose(InputState.Chinese, 1000);
        Assert.Null(policy.Observe(InputState.Chinese, 1010));
        Assert.Equal(InputState.Chinese, policy.Observe(InputState.English, 1020)); // the IME reacted to the keys
        Assert.Null(policy.Observe(InputState.English, 2000)); // later it is the user's own choice
    }
}

public class ProgramFinderTests
{
    private sealed class Fake : IProcessSource
    {
        public List<(uint Id, uint Parent, string Name, long Start, bool Console, string? Command)> List { get; } = [];
        public IReadOnlyList<ProcessEntry> All() => [.. List.Select(p => new ProcessEntry(p.Id, p.Parent, p.Name))];
        public long StartTime(uint id) => List.First(p => p.Id == id).Start;
        public bool IsConsoleProgram(uint id) => List.First(p => p.Id == id).Console;
        public string? CommandLine(uint id) => List.First(p => p.Id == id).Command;
    }

    private static IReadOnlyList<string> Names(params (uint, uint, string, long, bool, string?)[] processes)
    {
        var fake = new Fake();
        fake.List.AddRange(processes);
        return ProgramFinder.Names(1, fake);
    }

    [Fact]
    public void Stops_at_the_program_and_ignores_what_it_starts() => Assert.Equal(["claude", "pwsh"], Names(
        (1, 0, "pwsh.exe", 10, true, null), (2, 1, "claude.exe", 20, true, null), (3, 2, "bash.exe", 30, true, null), (4, 3, "python.exe", 40, true, null)));

    [Fact]
    public void Looks_through_nested_shells_and_window_programs() => Assert.Equal(["nvim", "cmd", "pwsh"], Names(
        (1, 0, "pwsh.exe", 10, true, null), (2, 1, "cmd.exe", 20, true, null), (3, 2, "nvim.exe", 30, true, null), (4, 2, "notepad.exe", 40, false, null)));

    [Fact]
    public void Ignores_a_reused_parent_id() => Assert.Equal(["pwsh"], Names(
        (1, 0, "pwsh.exe", 10, true, null), (2, 1, "old.exe", 5, true, null)));

    [Fact]
    public void Names_the_script_of_a_runtime() => Assert.Equal(["gemini-cli", "node", "pwsh"], Names(
        (1, 0, "pwsh.exe", 10, true, null), (2, 1, "node.exe", 20, true, @"""C:\n\node.exe"" --no-warnings ""C:\Users\a b\npm\node_modules\@google\gemini-cli\dist\index.js""")));

    [Theory]
    [InlineData("python -m http.server", "http.server")]
    [InlineData("python -u tool.py --x", "tool")]
    [InlineData("python -c pass", null)]
    [InlineData("python", null)]
    public void Reads_script_names(string command, string? expected) => Assert.Equal(expected, ProgramFinder.ScriptName(command));

    [Fact]
    public void Shell_rule_stays_while_a_command_without_a_rule_runs()
    {
        var config = new AppConfig { Apps = [new AppRule("WindowsTerminal.exe", "", InputState.EnglishKeyboard)], Terminal = [new TerminalRule("pwsh", InputState.English), new TerminalRule("Claude", InputState.Chinese)] };
        InputContext In(string programs) => new(1, "WindowsTerminal.exe", null, null, false, programs);
        Assert.Equal(InputState.Chinese, In("claude\npwsh").Rule(config));
        Assert.Equal(InputState.English, In("git\npwsh").Rule(config));
        Assert.Equal(In("pwsh").Key(config), In("git\npwsh").Key(config));
        Assert.Equal(InputState.EnglishKeyboard, In("cmd").Rule(config));
        Assert.Equal(InputState.EnglishKeyboard, In("").Rule(config));
    }

    [Fact]
    public void Compares_screens_by_line()
    {
        Assert.Equal(1, ConsoleScreens.Similarity("PS C:\\>  \n\n你好 abc", "PS C:\\>\nabc   "));
        Assert.True(ConsoleScreens.Similarity("a\nb\nc", "x\ny\nz") == 0);
    }
}

public class SystemProcessesTests
{
    [Fact]
    public void Lists_this_process_with_its_details()
    {
        var processes = new SystemProcesses();
        processes.Refresh();
        uint id = (uint)Environment.ProcessId;
        var own = Assert.Single(processes.All(), p => p.Id == id);
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), own.Name, ignoreCase: true);
        Assert.True(processes.StartTime(own.Parent) <= processes.StartTime(id));
        Assert.Contains(Path.GetFileNameWithoutExtension(own.Name), processes.CommandLine(id), StringComparison.OrdinalIgnoreCase);
        var explorer = processes.All().FirstOrDefault(p => p.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase));
        if (explorer.Id != 0) Assert.False(processes.IsConsoleProgram(explorer.Id));
    }
}

public class ModifierTapTests
{
    private const int LShift = 0xA0, RCtrl = 0xA3, LCtrl = 0xA2;
    private readonly ModifierTapDetector _detector = new();
    private Modifiers _held;
    private long _now = 1000;

    private TapEvent? Down(int vk, int after = 50) { var e = _detector.Key(vk, true, _held, false, _now += after); _held |= ModifierTap.FromKey(vk); return e; }
    private TapEvent? Up(int vk, int after = 50, bool mouse = false) { var e = _detector.Key(vk, false, _held, mouse, _now += after); _held &= ~ModifierTap.FromKey(vk); return e; }
    private string? Tap(int vk, int after = 50) { Down(vk, after); return Up(vk)?.Tap.ToString(); }

    [Fact]
    public void Recognizes_one_and_two_taps()
    {
        Assert.Equal("RCtrl", Tap(RCtrl));
        long first = _now - 50;
        Down(RCtrl);
        var second = Up(RCtrl);
        Assert.Equal("RCtrl x2", second?.Tap.ToString());
        Assert.Equal(first, second?.Since);
        Assert.Equal("RCtrl", Tap(RCtrl));
        Assert.Equal("RCtrl", Tap(RCtrl, after: 900));
    }

    [Fact]
    public void Ignores_shortcuts_long_presses_and_clicks()
    {
        Down(LCtrl); Down('C'); Up('C'); Assert.Null(Up(LCtrl));
        Down(LShift); Assert.Null(Up(LShift, after: 800));
        Down(LCtrl); Assert.Null(Up(LCtrl, mouse: true));
        Down(LShift); Down(LShift); Assert.Equal("LShift", Up(LShift)?.Tap.ToString()); // auto-repeat
    }

    [Fact]
    public void Typing_between_taps_breaks_the_pair()
    {
        Tap(LShift); Down('A'); Up('A');
        Assert.Equal("LShift", Tap(LShift));
    }

    [Fact]
    public void Two_keys_together_count_once_the_last_is_released()
    {
        Down(LCtrl); Down(LShift);
        Assert.Null(Up(LCtrl));
        Assert.Equal("LCtrl+LShift", Up(LShift)?.Tap.ToString());
    }

    [Theory]
    [InlineData("rctrl X2", "RCtrl x2")]
    [InlineData("LShift+LCtrl", "LCtrl+LShift")]
    [InlineData("Ctrl+Alt+1", null)]
    [InlineData("3", null)]
    [InlineData("", null)]
    public void Parses(string text, string? expected) => Assert.Equal(expected, ModifierTap.Parse(text)?.ToString());
}

public class RuleOptionTests
{
    private static ConfigStore Store(out string dir) => new(dir = Directory.CreateTempSubdirectory().FullName);

    [Theory]
    [InlineData("example.com/a?tab=1", InputState.Chinese)]           // expression first
    [InlineData("example.com/a", InputState.English)]                 // this host only
    [InlineData("www.example.com/a", InputState.EnglishKeyboard)]     // subdomains
    [InlineData("off.net", null)]
    public void Site_rule_kinds(string site, InputState? expected) => Assert.Equal(expected, SiteMatcher.Match(
    [
        new("example.com", InputState.EnglishKeyboard),
        new("example.com", InputState.English, SiteRuleKind.ExactHost),
        new(@"[?&]tab=1\b", InputState.Chinese, SiteRuleKind.Regex),
        new("(", InputState.Chinese, SiteRuleKind.Regex), // broken by hand: ignored
        new("off.net", InputState.Chinese, Enabled: false),
    ], site)?.State);

    [Fact]
    public void Other_keyboards_are_states()
    {
        var japanese = InputStates.ForLanguage(0x0411);
        Assert.True(new ImeSnapshot(0x04110411, true, 1).State.Meets(japanese));
        Assert.Equal(InputStates.ForLanguage(0x0407), new ImeSnapshot(0x04070407, true, 1).State);
        Assert.Equal(InputState.EnglishKeyboard, new ImeSnapshot(0x04090809, true, 1).State);
        Assert.Equal(InputState.Unknown, new ImeSnapshot(0, null, null).State);
        var store = Store(out string dir);
        store.SetAppRule("a.exe", "A", japanese);
        Assert.Contains("Language:0411", File.ReadAllText(Path.Combine(dir, "config.json")));
        Assert.Equal(japanese, new ConfigStore(dir).Current.Apps[0].State);
    }

    [Fact]
    public void Exports_and_imports_everything_and_refuses_other_files()
    {
        var store = Store(out string dir);
        store.SetSiteRule("^x", InputState.English, SiteRuleKind.Regex);
        store.SetSiteEnabled("^x", false, SiteRuleKind.Regex);
        store.SetTerminalRule("claude", InputState.Chinese);
        store.SetAppIndicator("a.exe", "A", true);
        store.SetShortcut(ShortcutAction.Cycle, "RCtrl");
        store.SetIndicatorText(InputState.Chinese, "拼");
        string file = Path.Combine(dir, "export.json");
        store.Export(file);

        var other = Store(out string otherDir);
        other.SetAppRule("mine.exe", "", InputState.Chinese);
        string wrong = Path.Combine(dir, "wrong.json");
        foreach (string text in new[] { "{}", "[1]", "nonsense", """{"Apps":[{"State":"Nope"}],"Sites":[]}""" })
        {
            File.WriteAllText(wrong, text);
            Assert.False(other.Import(wrong));
        }
        Assert.Equal("mine.exe", other.Current.Apps[0].Process);

        Assert.True(other.Import(file));
        Assert.Equal(new SiteRule("^x", InputState.English, SiteRuleKind.Regex, false), Assert.Single(other.Current.Sites));
        Assert.True(Assert.Single(other.Current.Apps).HideIndicator);
        Assert.Equal("RCtrl", Assert.Single(other.Current.Shortcuts).Keys);
        Assert.Equal(new StateText(InputState.Chinese, "拼"), Assert.Single(other.Current.IndicatorTexts));
        Assert.Contains("mine.exe", File.ReadAllText(Path.Combine(otherDir, "config.json.before-import")));
        Assert.Equal("claude", new ConfigStore(otherDir).Current.Terminal[0].Program);
    }

    [Fact]
    public void Removing_the_last_option_removes_the_rule_and_taps_replace_each_other()
    {
        var store = Store(out _);
        store.SetAppIndicator("a.exe", "A", true);
        store.SetAppIndicator("a.exe", "A", false);
        Assert.Empty(store.Current.Apps);
        store.SetShortcut(ShortcutAction.Chinese, "LShift");
        store.SetShortcut(ShortcutAction.English, "LShift x2");
        Assert.Equal(ShortcutAction.English, Assert.Single(store.Current.Shortcuts).Action);
    }

    [Fact]
    public void Settings_from_the_previous_version_still_load()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, "config.json"), """{"Enabled":true,"Apps":[{"Process":"a.exe","Name":"A","State":"Chinese","EnglishPunctuation":true}],"Sites":[{"Pattern":"github.com","State":"English"}],"Terminal":[{"Program":"pwsh","State":"English"}],"Indicator":"BottomCenter"}""");
        var config = new ConfigStore(dir).Current;
        Assert.True(config.Sites[0].Enabled && config.Terminal[0].Enabled && config.Apps[0].EnglishPunctuation && config.ShowCapsLock);
        Assert.Equal((IndicatorPosition.BottomCenter, IndicatorSize.Medium), (config.Indicator, config.IndicatorSize));
        Assert.Equal([InputState.Chinese, InputState.English], config.Cycle);
    }
}

public class InstalledStateTests
{
    [Fact]
    public void Only_installed_keyboards_are_offered()
    {
        Assert.Equal([InputState.Chinese, InputState.English, InputState.EnglishKeyboard], InputStates.For([0x1009, 0x0804, 0x0409]));
        Assert.Equal([InputState.EnglishKeyboard, InputStates.ForLanguage(0x0407)], InputStates.For([0x0407, 0x0409]));
        Assert.Equal([InputState.EnglishKeyboard, InputStates.ForLanguage(0x0411, InputState.Chinese), InputStates.ForLanguage(0x0411, InputState.English)],
            InputStates.For([0x0411, 0x0409]));
        Assert.Empty(InputStates.For([]));
    }

    [Fact]
    public void Any_keyboard_can_be_the_default()
    {
        var japanese = InputStates.ForLanguage(0x0411);
        string dir = Directory.CreateTempSubdirectory().FullName;
        new ConfigStore(dir).Update(c => c.WithDefaultState(japanese));
        var config = new ConfigStore(dir).Current;
        Assert.Equal(japanese, config.DefaultState);
        Assert.Equal(japanese, new SwitchPolicy().Enter(new InputContext(1, "a.exe", null, null, false), config, 0));
        Assert.Equal(InputState.English, config.WithDefaultState(InputState.English).DefaultState);
        Assert.Null(new AppConfig().DefaultState);
    }
}

public class JapaneseAndKoreanTests
{
    private const int Japanese = 0x0411, Korean = 0x0412;
    private static readonly MethodId J = new(Japanese, Guid.NewGuid(), Guid.NewGuid());

    [Theory]
    [InlineData(Japanese, true, 0x19, InputState.Chinese)]  // hiragana
    [InlineData(Japanese, true, 0x1B, InputState.Chinese)]  // katakana
    [InlineData(Japanese, true, 0x18, InputState.Unknown)]  // full-width letters
    [InlineData(Japanese, true, 0x10, InputState.English)]
    [InlineData(Japanese, false, 0x19, InputState.English)]
    [InlineData(Japanese, true, null, InputState.Chinese)]
    [InlineData(Japanese, null, null, InputState.Unknown)]
    [InlineData(Korean, true, 1, InputState.Chinese)]
    [InlineData(Korean, true, 0, InputState.English)]
    [InlineData(Korean, false, 0, InputState.English)]
    [InlineData(Korean, true, 0x18, InputState.Unknown)]    // full-width letters
    [InlineData(Korean, true, 0x09, InputState.Chinese)]    // Hangul after full-width letters
    [InlineData(Korean, false, 1, InputState.English)]
    [InlineData(Japanese, true, 0x13, InputState.Chinese)]  // half-width katakana
    [InlineData(Japanese, false, 0, InputState.English)]
    public void Reading_tells_the_mode(int language, bool? open, int? conversion, InputState mode)
    {
        var state = new ImeSnapshot(language | language << 16, open, conversion).State;
        Assert.Equal(InputStates.ForLanguage(language, mode), state);
        Assert.Equal((language, mode), (state.Language(), state.Mode()));
    }

    // Written as measured with ImeProbe: o is the open status, c the conversion mode.
    [Theory]
    [InlineData(Japanese, true, 0x19, "c00 o01 c19")]
    [InlineData(Japanese, true, 0x1B, "c00 o01 c1B")]  // the kind of kana stays
    [InlineData(Japanese, true, 0x00, "c00 o01 c09")]
    [InlineData(Japanese, true, null, "o01")]
    [InlineData(Japanese, false, 0x19, "c00 o00")]     // only closing it would break its own key
    [InlineData(Japanese, false, null, "o00")]
    [InlineData(Korean, true, 0x00, "o01 c01")]
    [InlineData(Korean, true, 0x01, "o01")]
    [InlineData(Korean, false, 0x01, "o00 c00")]
    [InlineData(Korean, false, 0x00, "o00")]
    public void Setting_the_mode_writes_what_the_method_needs(int language, bool native, int? mode, string expected) =>
        Assert.Equal(expected, string.Join(' ', ImeController.OtherModeWrites(language, native, mode)
            .Select(w => $"{(w.Command == Native.IMC_SETOPENSTATUS ? 'o' : 'c')}{w.Value:X2}")));

    [Fact]
    public void The_method_keeps_its_mode()
    {
        var kana = InputStates.ForMethod(J, InputState.Chinese);
        Assert.Equal(kana, new ImeSnapshot(0x04110411, true, 0x19, Method: J).State);
        Assert.Equal(kana, new ImeSnapshot(0x04110411, true, 0x19, SoleMethod: J).IdentifiedState);
        Assert.Equal(InputStates.ForLanguage(Japanese, InputState.Chinese), kana.General());
    }

    [Fact]
    public void A_rule_without_a_mode_is_met_by_every_mode()
    {
        foreach (var mode in new[] { InputState.Chinese, InputState.English })
        {
            var state = InputStates.ForMethod(J, mode);
            Assert.True(state.Meets(InputStates.ForLanguage(Japanese)));
            Assert.True(state.Meets(InputStates.ForMethod(J, InputState.Unknown)));
            Assert.True(state.Meets(InputStates.ForLanguage(Japanese, mode)));
            Assert.False(InputStates.ForLanguage(Japanese).Meets(InputStates.ForLanguage(Japanese, mode)));
            Assert.False(state.Meets(mode)); // plain Chinese and English belong to the Chinese input method
        }
        Assert.False(InputStates.ForLanguage(Japanese, InputState.English).Meets(InputStates.ForLanguage(Japanese, InputState.Chinese)));
        Assert.False(InputStates.ForLanguage(Japanese, InputState.English).Meets(InputStates.ForLanguage(Korean, InputState.English)));
    }

    [Fact]
    public void Settings_store_the_mode()
    {
        foreach (var (state, text) in new[]
        {
            (InputStates.ForLanguage(Japanese, InputState.Chinese), "Language:0411:Native"), (InputStates.ForLanguage(Korean, InputState.English), "Language:0412:English"),
            (InputStates.ForLanguage(Japanese), "Language:0411"), (InputStates.ForMethod(J, InputState.Chinese), $"Method:0411{J.Clsid:B}{J.Profile:B}:Native"),
        })
        {
            Assert.Equal(text, InputStates.Text(state));
            Assert.Equal(state, InputStates.Parse(text));
        }
        foreach (string bad in new[] { "Language:0411:Chinese", "Language:0411:", "Language:0407:Native", "Language::Native" }) Assert.Null(InputStates.Parse(bad));
    }

    [Fact]
    public void Colors_and_texts_chosen_for_the_language_cover_its_modes()
    {
        var kana = InputStates.ForLanguage(Japanese, InputState.Chinese);
        var config = new AppConfig { IndicatorColors = [new(InputStates.ForLanguage(Japanese), "#010203")], IndicatorTexts = [new(InputStates.ForLanguage(Japanese), "JP")] };
        Assert.Equal("#010203", IndicatorPalette.Hex(IndicatorPalette.Of(kana, config, false).Back));
        Assert.Equal("JP", IndicatorPalette.TextOf(kana, config));
        var usual = new AppConfig();
        Assert.Equal(IndicatorPalette.Of(InputState.English, usual, false), IndicatorPalette.Of(InputStates.ForLanguage(Japanese, InputState.English), usual, false));
        Assert.NotEqual(IndicatorPalette.Of(InputState.Chinese, usual, false), IndicatorPalette.Of(kana, usual, false));
    }
}

public class InputMethodStateTests
{
    private static readonly MethodId A = new(0x0804, Guid.NewGuid(), Guid.NewGuid()), B = new(0x0804, Guid.NewGuid(), Guid.NewGuid()), J = new(0x0411, Guid.NewGuid(), Guid.NewGuid());
    private static readonly InputState AChinese = InputStates.ForMethod(A, InputState.Chinese), BChinese = InputStates.ForMethod(B, InputState.Chinese), BEnglish = InputStates.ForMethod(B, InputState.English);

    [Fact]
    public void Each_method_of_a_language_is_offered_when_there_are_several()
    {
        IReadOnlyList<InputMethod> Choices(int language) => language == 0x0804 ? [new(A, "A"), new(B, "B")] : [];
        Assert.Equal([AChinese, InputStates.ForMethod(A, InputState.English), BChinese, BEnglish, InputState.EnglishKeyboard], InputStates.For([0x0409, 0x0804], Choices));
        Assert.Equal([InputState.EnglishKeyboard, InputStates.ForMethod(J, InputState.Chinese), InputStates.ForMethod(J, InputState.English)], InputStates.For([0x0411, 0x0409], l => l == 0x0411 ? [new(J, "J")] : []));
    }

    [Fact]
    public void Methods_with_the_same_name_in_different_languages_are_told_apart()
    {
        MethodId korean = new(0x0412, Guid.NewGuid(), Guid.NewGuid());
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en");
        try
        {
            Assert.Equal(["Pinyin", "Microsoft IME (Japanese)", "Microsoft IME (Korean)"],
                InputMethods.Distinct([new(A, "Pinyin"), new(J, "Microsoft IME"), new(korean, "Microsoft IME")]).Select(m => m.Name));
            Assert.Equal(["Microsoft IME", "Pinyin"], InputMethods.Distinct([new(J, "Microsoft IME"), new(A, "Pinyin")]).Select(m => m.Name));
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public void A_general_wish_is_met_by_any_method()
    {
        Assert.True(BChinese.Meets(InputState.Chinese));
        Assert.True(BChinese.Meets(BChinese));
        Assert.False(BChinese.Meets(AChinese));
        Assert.False(BChinese.Meets(InputState.English));
        Assert.False(InputState.Chinese.Meets(BChinese));
        Assert.Equal(InputStates.ForLanguage(0x0411), InputStates.ForMethod(J, InputState.Unknown).General());
    }

    [Fact]
    public void Reading_names_the_method_only_when_it_belongs_to_the_layout()
    {
        Assert.Equal(BChinese, new ImeSnapshot(0x08040804, true, 1, ImeKind.Other, B).State);
        Assert.Equal(BEnglish, new ImeSnapshot(0x08040804, true, 0, ImeKind.MicrosoftPinyin, B).State);
        Assert.Equal(InputState.EnglishKeyboard, new ImeSnapshot(0x04090409, true, 1, ImeKind.Other, B).State);
        Assert.Equal(InputState.Unknown, new ImeSnapshot(0x08040804, null, null, ImeKind.Other, B).State);
        Assert.Equal(InputState.Chinese, new ImeSnapshot(0x08040804, true, 1).State);
    }

    [Fact]
    public void Settings_store_the_method_itself_not_its_number()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        var store = new ConfigStore(dir);
        store.SetAppRule("a.exe", "A", BEnglish);
        store.SetSiteRule("x.jp", InputStates.ForMethod(J, InputState.Unknown));
        store.SetShortcut((ShortcutAction)(int)BChinese, "RCtrl");
        store.SetShortcut(ShortcutAction.Cycle, "RAlt");
        string text = File.ReadAllText(Path.Combine(dir, "config.json"));
        Assert.Contains($"Method:0804{B.Clsid:B}{B.Profile:B}:English", text);
        Assert.Contains($"Method:0411{J.Clsid:B}{J.Profile:B}\"", text);
        var config = new ConfigStore(dir).Current;
        Assert.Equal(BEnglish, config.Apps[0].State);
        Assert.Equal([(ShortcutAction)(int)BChinese, ShortcutAction.Cycle], config.Shortcuts.Select(s => s.Action));
        foreach (string bad in new[] { "Method:", "Method:0804{x}", $"Method:0804{B.Clsid:B}{B.Profile:B}:Other", "Language:zz", "7", "" }) Assert.Null(InputStates.Parse(bad));
    }

    [Fact]
    public void Policy_accepts_any_method_for_a_general_rule()
    {
        var policy = new SwitchPolicy();
        var place = new InputContext(1, "a.exe", null, null, false);
        policy.Enter(place, new AppConfig { Apps = [new AppRule("a.exe", "", InputState.Chinese)] }, 0);
        Assert.Null(policy.Observe(BChinese, 10));
        policy.Enter(place, new AppConfig { Apps = [new AppRule("a.exe", "", AChinese)] }, 0);
        Assert.Equal(AChinese, policy.Observe(BChinese, 10));
    }
}

public class IndicatorTests
{
    private static readonly InputState Pinyin = InputStates.ForMethod(new MethodId(0x0804, Guid.NewGuid(), Guid.NewGuid()), InputState.Chinese);
    private static readonly BadgeColors Own = new(Color.FromArgb(1, 2, 3), Color.FromArgb(4, 5, 6));

    private static ConfigStore Store(out string dir) => new(dir = Directory.CreateTempSubdirectory().FullName);

    [Fact]
    public void Colors_from_version_0_4_look_the_same()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, "config.json"), """{"IndicatorColors":[{"State":"Chinese","Color":"#FFEE00"},{"State":"English","Color":"red"}]}""");
        var config = new ConfigStore(dir).Current;
        Assert.Equal((IndicatorContent.Short, IndicatorScheme.Colorful), (config.IndicatorContent, config.IndicatorScheme));
        Assert.Equal(("#FFEE00", "#000000"), Hex(IndicatorPalette.Of(InputState.Chinese, config, false)));
        Assert.Equal(("#2B6CD4", "#FFFFFF"), Hex(IndicatorPalette.Of(InputState.English, config, false))); // not a color
        Assert.Equal(("#4A4F57", "#FFFFFF"), Hex(IndicatorPalette.Of(InputState.EnglishKeyboard, config, true)));
    }

    [Fact]
    public void Own_colors_win_over_the_scheme_and_can_be_reset()
    {
        var store = Store(out string dir);
        store.Update(c => c with { IndicatorScheme = IndicatorScheme.Dark });
        var scheme = IndicatorPalette.Of(InputState.Chinese, store.Current, false);
        store.SetIndicatorColors(InputState.Chinese, Own);
        var config = new ConfigStore(dir).Current;
        Assert.Equal(Hex(Own), Hex(IndicatorPalette.Of(InputState.Chinese, config, false)));
        Assert.Equal(Hex(Own), Hex(IndicatorPalette.Of(Pinyin, config, false)));
        Assert.Equal(scheme, IndicatorPalette.Of(InputState.English, config, false));
        store.SetIndicatorColors(Pinyin, null);
        Assert.Equal(scheme, IndicatorPalette.Of(Pinyin, store.Current, false));
    }

    [Fact]
    public void Tinted_icon_keeps_its_ground_and_cuts_the_sign_out()
    {
        const int Green = unchecked((int)0xFF07C160), White = -1, Clear = 0, Edge = 0x4007C160;
        int[] tile = [Clear, Edge, Green, Green, Green, White];
        IconTint.Apply(tile, Color.FromArgb(1, 2, 3));
        Assert.Equal([0x00010203, 0x40010203, unchecked((int)0xFF010203), unchecked((int)0xFF010203), unchecked((int)0xFF010203), 0x00010203], tile);
        int[] plain = [Clear, White, White]; // a sign without a ground stays whole
        IconTint.Apply(plain, Color.Black);
        Assert.Equal([0, unchecked((int)0xFF000000), unchecked((int)0xFF000000)], plain);
        IconTint.Apply([Clear], Color.Black);
    }

    [Fact]
    public void One_picked_color_is_used_for_all_states_without_colors_of_their_own()
    {
        var store = Store(out string dir);
        store.SetIndicatorCustom(Own);
        store.SetIndicatorColors(InputState.English, IndicatorPalette.Presets[0]);
        var config = new ConfigStore(dir).Current;
        foreach (var state in new[] { InputState.Chinese, Pinyin, InputState.EnglishKeyboard, InputState.Unknown })
            Assert.Equal(Hex(Own), Hex(IndicatorPalette.Of(state, config, true)));
        Assert.Equal(Hex(IndicatorPalette.Presets[0]), Hex(IndicatorPalette.Of(InputState.English, config, true)));
        Assert.True(IndicatorPalette.HasOwn(InputState.English, config) && !IndicatorPalette.HasOwn(Pinyin, config));
    }

    [Fact]
    public void Only_the_system_scheme_follows_windows()
    {
        foreach (var scheme in Enum.GetValues<IndicatorScheme>())
        {
            var config = new AppConfig { IndicatorScheme = scheme };
            Assert.Equal(scheme == IndicatorScheme.System, IndicatorPalette.Of(InputState.Chinese, config, true) != IndicatorPalette.Of(InputState.Chinese, config, false));
        }
    }

    [Fact]
    public void Own_text_is_kept_per_state_and_blank_removes_it()
    {
        var store = Store(out string dir);
        store.SetIndicatorText(InputState.Chinese, " 中文 ");
        store.SetIndicatorText(Pinyin, "拼音");
        var config = new ConfigStore(dir).Current;
        Assert.Equal(("中文", "拼音", null), (IndicatorPalette.TextOf(InputState.Chinese, config), IndicatorPalette.TextOf(Pinyin, config), IndicatorPalette.TextOf(InputState.English, config)));
        store.SetIndicatorText(Pinyin, "  ");
        Assert.Empty(store.Current.IndicatorTexts);
    }

    private static (string, string) Hex(BadgeColors c) => (IndicatorPalette.Hex(c.Back), IndicatorPalette.Hex(c.Text));
}
