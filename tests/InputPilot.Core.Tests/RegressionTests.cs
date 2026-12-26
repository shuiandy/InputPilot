using InputPilot.Core.Browser;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Input;
using static InputPilot.Core.Ime.InputState;

namespace InputPilot.Core.Tests;

public sealed class RegressionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("inputpilot-regression-").FullName;
    private static readonly InputContext Editor = new(1, "editor.exe", null, null, false);
    private static readonly AppConfig Rules = new() { Apps = [new("editor.exe", "Editor", English)] };

    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData("""{"Apps":[null],"Sites":[]}""")]
    [InlineData("""{"Apps":null,"Sites":null}""")]
    [InlineData("""{"Apps":[{}],"Sites":[]}""")]
    [InlineData("""{"Apps":[{"Process":null,"Name":"A","State":"English"}],"Sites":[]}""")]
    [InlineData("""{"Apps":[],"Sites":[{"State":"Chinese"}]}""")]
    [InlineData("""{"Apps":[],"Sites":[{"Pattern":"a.org","Kind":77,"State":"Chinese"}]}""")]
    [InlineData("""{"Apps":[],"Sites":[],"Terminal":[null]}""")]
    [InlineData("""{"Apps":[],"Sites":[],"IndicatorColors":[null]}""")]
    [InlineData("""{"Apps":[],"Sites":[],"IndicatorTexts":[null]}""")]
    [InlineData("""{"Apps":[],"Sites":[],"Shortcuts":[null]}""")]
    [InlineData("""{"Apps":[],"Sites":[],"Cycle":null}""")]
    [InlineData("""{"Apps":[],"Sites":[],"IndicatorSize":45}""")]
    public void Invalid_records_do_not_replace_settings_or_backup(string json)
    {
        var store = new ConfigStore(_dir);
        store.SetAppRule("editor.exe", "Editor", English);
        var before = store.Current;
        string file = Path.Combine(_dir, "config.json"), backup = file + ".before-import";
        string original = File.ReadAllText(file);
        File.WriteAllText(backup, "previous backup");
        string other = Path.Combine(_dir, "other.json");
        File.WriteAllText(other, json);
        Assert.False(store.Import(other, out var field));
        Assert.NotNull(field);
        Assert.Same(before, store.Current);
        Assert.Equal(original, File.ReadAllText(file));
        Assert.Equal("previous backup", File.ReadAllText(backup));
        File.WriteAllText(file, json);
        Assert.Empty(new ConfigStore(_dir).Current.Apps);
        Assert.Equal(json, File.ReadAllText(file + ".bad"));
    }

    [Theory]
    [InlineData("""{"Process":"bad.exe","Name":"Bad","State":"Nonsense"}""")]
    [InlineData("""{"Process":null,"Name":"Bad","State":"English"}""")]
    [InlineData("""{"Process":" ","Name":"Bad","State":"English"}""")]
    [InlineData("null")]
    [InlineData("5")]
    public void One_invalid_rule_at_startup_leaves_the_others(string bad)
    {
        string file = Path.Combine(_dir, "config.json");
        string json = $$"""
            {"Enabled":false,"Apps":[{"Process":"a.exe","Name":"A","State":"English"},{{bad}},{"Process":"b.exe","Name":"B","State":"Chinese"},{{bad}}],
             "Sites":[{"Pattern":"a.org","State":"Chinese"},{"Pattern":"(","Kind":"Regex","State":"Chinese"}],"IndicatorSize":45,"RestoreManual":true}
            """;
        File.WriteAllText(file, json);
        var store = new ConfigStore(_dir);
        Assert.Equal(["a.exe", "b.exe"], store.Current.Apps.Select(r => r.Process));
        Assert.Equal("a.org", Assert.Single(store.Current.Sites).Pattern);
        Assert.False(store.Current.Enabled);
        Assert.True(store.Current.RestoreManual);
        Assert.Equal(new AppConfig().IndicatorSize, store.Current.IndicatorSize);
        Assert.Equal(["Apps[1]", "Apps[3]", "IndicatorSize", "Sites[1]"], store.Problem!.Skipped.Order());
        Assert.Equal(json, File.ReadAllText(file + ".bad"));
        Assert.False(store.Import(file)); // importing stays all or nothing

        store.SetAppRule("c.exe", "C", English);
        store = new ConfigStore(_dir);
        Assert.Null(store.Problem);
        Assert.Equal(3, store.Current.Apps.Count);
        Assert.Equal(json, File.ReadAllText(file + ".bad"));
    }

    [Theory]
    [InlineData("{ nope")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"Apps":[null],"Apps":[null]}""")]
    public void A_file_that_cannot_be_read_gives_defaults_and_says_so(string text)
    {
        File.WriteAllText(Path.Combine(_dir, "config.json"), text);
        var store = new ConfigStore(_dir);
        Assert.Empty(store.Current.Apps);
        Assert.Empty(store.Problem!.Skipped);
        Assert.Equal(text, File.ReadAllText(Path.Combine(_dir, "config.json.bad")));
    }

    [Fact]
    public void Edits_outside_the_effective_rule_never_undo_a_manual_switch()
    {
        var policy = new SwitchPolicy();
        policy.Enter(Editor, Rules, 0);
        policy.Observe(English, 100);
        policy.Observe(Chinese, 800);
        Assert.False(policy.IsNewPlace(Editor, Rules with { IndicatorSize = IndicatorSize.Large }));
        Assert.False(policy.IsNewPlace(Editor, Rules with { Shortcuts = [new(ShortcutAction.Cycle, "RCtrl")] }));
        Assert.False(policy.IsNewPlace(Editor, Rules with { Default = DefaultAction.Keep }));
        Assert.False(policy.IsNewPlace(Editor, Rules with { Apps = [Rules.Apps[0] with { EnglishPunctuation = true }, new("b.exe", "", Chinese)] }));
        Assert.True(policy.IsNewPlace(Editor, Rules with { Enabled = false }));
        Assert.True(policy.IsNewPlace(Editor, new AppConfig()));
    }

    [Fact]
    public void A_new_rule_supersedes_previous_automatic_readings_and_manual_choices()
    {
        var policy = new SwitchPolicy();
        var config = Rules with { RestoreManual = true };
        policy.Enter(Editor, config, 0);
        policy.Observe(English, 100);
        var changed = config with { Apps = [Rules.Apps[0] with { State = Chinese }] };
        Assert.True(policy.IsNewPlace(Editor, changed));
        Assert.Equal(Chinese, policy.Enter(Editor, changed, 500));
        policy.Observe(EnglishKeyboard, 1500);
        Assert.Equal(EnglishKeyboard, policy.Enter(Editor, changed, 2000));
        Assert.Equal(English, policy.Enter(Editor, config, 3000));
        policy.Enter(Editor, new AppConfig(), 4000);
        policy.Observe(Chinese, 5000);
        Assert.Equal(English, policy.Enter(Editor, config, 6000));
    }

    [Fact]
    public void Host_rules_survive_independent_edits_and_same_window_navigation()
    {
        var store = new ConfigStore(_dir);
        const string host = "example.org";
        store.SetSiteRule(host, Chinese);
        store.SetSiteRule(host, English, SiteRuleKind.ExactHost);
        store = new ConfigStore(_dir);
        Assert.Equal(2, store.Current.Sites.Count);
        var main = new InputContext(1, "chrome.exe", null, host, false);
        var sub = main with { Site = "shop.example.org" };
        var policy = new SwitchPolicy();
        Assert.Equal(English, policy.Enter(main, store.Current, 0));
        Assert.True(policy.IsNewPlace(sub, store.Current));
        Assert.Equal(Chinese, policy.Enter(sub, store.Current, 100));
        store.SetSiteEnabled(host, false, SiteRuleKind.ExactHost);
        Assert.Equal(Chinese, main.Rule(store.Current));
        store.SetSiteRule(host, null, SiteRuleKind.ExactHost);
        Assert.Equal(SiteRuleKind.WithSubdomains, Assert.Single(store.Current.Sites).Kind);
    }

    [Fact]
    public void Regex_escapes_keep_their_case_in_settings_and_manual_memory()
    {
        var store = new ConfigStore(_dir);
        store.SetSiteRule(@"^example\.org/\d+$", Chinese, SiteRuleKind.Regex);
        store.SetSiteRule(@"^example\.org/\D+$", English, SiteRuleKind.Regex);
        var config = new ConfigStore(_dir).Current with { RestoreManual = true };
        Assert.Equal(2, config.Sites.Count);
        var digits = new InputContext(1, "chrome.exe", null, "example.org/123", false);
        var letters = digits with { Site = "example.org/abc" };
        var policy = new SwitchPolicy();
        Assert.Equal(Chinese, policy.Enter(digits, config, 0));
        policy.Observe(EnglishKeyboard, 1000);
        Assert.Equal(English, policy.Enter(letters, config, 2000));
        Assert.Equal(EnglishKeyboard, policy.Enter(digits, config, 3000));
    }

    [Fact]
    public void Pending_shortcuts_expire_and_cannot_move_to_another_control_or_window()
    {
        var request = new ShortcutRequest(Chinese, new(1, 2), 1000);
        Assert.True(request.ValidFor(new(1, 2), 1010));
        Assert.False(request.ValidFor(new(1, 3), 1010));
        Assert.False(request.ValidFor(new(2, 2), 1010));
        Assert.False(request.ValidFor(default, 1010));
        Assert.False(request.ValidFor(new(1, 2), 2501));
    }

    [Fact]
    public void Losing_focus_discards_text_and_whole_pairs_but_releases_previously_held_modifiers()
    {
        KeyboardHook.INPUT Key(ushort vk, bool up = false) => KeyboardHook.Input(vk, 0, up ? 2u : 0u, 123);
        var cleanup = PunctuationFilter.ModifierReleases([Key(0xA0, true), Key(65), Key(65, true), Key(0xA3), Key(0xA3, true)]);
        var release = Assert.Single(cleanup).key;
        Assert.Equal(0xA0, release.vk);
        Assert.Equal(2u, release.flags);
        Assert.Equal(KeyboardHook.Own, release.extra);
    }

    [Fact]
    public void Only_the_remaining_method_can_satisfy_an_old_specific_rule()
    {
        var a = new MethodId(0x0804, Guid.NewGuid(), Guid.NewGuid());
        var b = new MethodId(0x0804, Guid.NewGuid(), Guid.NewGuid());
        var wanted = InputStates.ForMethod(a, Chinese);
        var removed = InputStates.ForMethod(b, Chinese);
        var snapshot = new ImeSnapshot(0x0804, true, 1, SoleMethod: a);
        Assert.Equal(Chinese, snapshot.State);
        Assert.True(snapshot.IdentifiedState.Meets(wanted));
        Assert.False(snapshot.IdentifiedState.Meets(removed));
        var policy = new SwitchPolicy();
        policy.Enter(Editor, Rules with { Apps = [Rules.Apps[0] with { State = wanted }] }, 0);
        Assert.Null(policy.Observe(snapshot.State, 100, snapshot.IdentifiedState));
        Assert.Equal(Unknown, (snapshot with { Open = null }).IdentifiedState);
    }

    [Fact]
    public void Cycle_editor_keeps_general_and_disabled_states_without_overlapping_choices()
    {
        var a = InputStates.ForMethod(new MethodId(0x0804, Guid.NewGuid(), Guid.NewGuid()), Chinese);
        var b = InputStates.ForMethod(new MethodId(0x0804, Guid.NewGuid(), Guid.NewGuid()), Chinese);
        Assert.Equal([Chinese, a, b, English], InputStates.CycleOptions([a, b], [Chinese, English]));
        Assert.Equal([English, b, a], InputStates.ChangeCycle([English, b], a, true));
        Assert.Equal([English, Chinese], InputStates.ChangeCycle([a, English, b], Chinese, true));
        Assert.Equal([English, a], InputStates.ChangeCycle([Chinese, English], a, true));
        Assert.Equal([Chinese, English, b], InputStates.CycleOptions([Chinese, English], [b]));
    }

    [Fact]
    public void Shortcut_still_settles_while_automatic_switching_is_paused()
    {
        var policy = new SwitchPolicy();
        var paused = Rules with { Enabled = false };
        Assert.Equal(English, policy.Enter(Editor, paused, 0));
        Assert.Null(policy.Observe(Chinese, 100)); // rule does not retry while paused
        policy.Choose(Chinese, 1000);
        Assert.Equal(Chinese, policy.Observe(English, 1050)); // shortcut retries during settle
        Assert.Null(policy.Observe(English, 1500));
    }

    [Fact]
    public void Setting_unknown_state_removes_an_otherwise_empty_app_rule()
    {
        var store = new ConfigStore(_dir);
        store.SetAppRule("empty.exe", "Empty", Unknown);
        Assert.Empty(store.Current.Apps);
        store.SetAppPunctuation("keep.exe", "Keep", true);
        store.SetAppRule("keep.exe", "Keep", Unknown);
        Assert.Equal("keep.exe", Assert.Single(store.Current.Apps).Process);
    }

    [Fact]
    public void Readding_disabled_site_or_terminal_rules_can_enable_them()
    {
        var store = new ConfigStore(_dir);
        store.SetSiteRule("example.org", English);
        store.SetSiteEnabled("example.org", false, SiteRuleKind.WithSubdomains);
        store.SetSiteRule("example.org", Chinese);
        Assert.False(Assert.Single(store.Current.Sites).Enabled);
        store.SetSiteRule("example.org", Chinese, enable: true);
        Assert.True(Assert.Single(store.Current.Sites).Enabled);

        store.SetTerminalRule("pwsh", English);
        store.SetTerminalEnabled("pwsh", false);
        store.SetTerminalRule("pwsh", Chinese);
        Assert.False(Assert.Single(store.Current.Terminal).Enabled);
        store.SetTerminalRule("pwsh", Chinese, enable: true);
        Assert.True(Assert.Single(store.Current.Terminal).Enabled);
    }

    [Fact]
    public void Config_problem_clears_after_update_or_import()
    {
        string file = Path.Combine(_dir, "config.json");
        File.WriteAllText(file, "{ bad");
        var store = new ConfigStore(_dir);
        Assert.NotNull(store.Problem);
        store.SetAppRule("a.exe", "A", English);
        Assert.Null(store.Problem);

        File.WriteAllText(file, "{ bad");
        var store2 = new ConfigStore(_dir);
        Assert.NotNull(store2.Problem);
        string valid = Path.Combine(_dir, "valid.json");
        File.WriteAllText(valid, """{"Apps":[],"Sites":[]}""");
        Assert.True(store2.Import(valid));
        Assert.Null(store2.Problem);
    }

    [Fact]
    public void Resetting_tap_detector_breaks_a_pending_double_tap()
    {
        var detector = new ModifierTapDetector();
        Assert.Null(detector.Key(0xA3, true, Modifiers.None, false, 100));
        Assert.Equal(new ModifierTap(Modifiers.RCtrl, false), detector.Key(0xA3, false, Modifiers.RCtrl, false, 150)?.Tap);
        detector.Reset();
        Assert.Null(detector.Key(0xA3, true, Modifiers.None, false, 200));
        Assert.Equal(new ModifierTap(Modifiers.RCtrl, false), detector.Key(0xA3, false, Modifiers.RCtrl, false, 250)?.Tap);
    }

    [Fact]
    public void Normalize_pattern_strips_only_leading_wildcard()
    {
        Assert.Equal("example.com", SiteMatcher.NormalizePattern("*.example.com"));
        Assert.Equal("example.com/x", SiteMatcher.NormalizePattern("https://*.example.com/x"));
        Assert.Equal("example.com/a*.b", SiteMatcher.NormalizePattern("example.com/a*.b"));
    }
}
