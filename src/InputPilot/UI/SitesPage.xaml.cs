using InputPilot.Core.Browser;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Languages;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace InputPilot.UI;

public sealed partial class SitesPage : Page
{
    private readonly ConfigStore _config = App.Current.Config;
    private readonly IReadOnlyList<InputState> _states = Labels.States;
    private IReadOnlyList<InputState> _barStates = [];
    private bool _loading;

    public SitesPage()
    {
        InitializeComponent();
        NewKind.ItemsSource = (string[])[Texts.Get("sites.withSubdomains"), Texts.Get("sites.exactHost"), Texts.Get("sites.regex")];
        NewKind.SelectedIndex = 0;
        NewState.ItemsSource = Labels.Names(_states);
        NewState.SelectedIndex = _states.ToList().IndexOf(Labels.Suggested(InputState.English));
        if (App.Current.Status?.Context.Site is { } site) Pattern.Text = SiteMatcher.Host(site);
        Loaded += (_, _) => { _config.Changed += OnConfig; Refresh(); };
        Unloaded += (_, _) => _config.Changed -= OnConfig;
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        _loading = true;
        var config = _config.Current;
        _barStates = Labels.StatesWith(config.AddressBar);
        AddressBar.ItemsSource = Labels.Names(_barStates).Prepend(Texts.Get("sites.barNone")).ToList();
        AddressBar.SelectedIndex = _barStates.ToList().IndexOf(config.AddressBar) + 1;
        Rules.ItemsSource = config.Sites.Select(r => new SwitchableRuleItem(r.Pattern, Describe(r), r.State, r.Enabled,
            s => _config.SetSiteRule(r.Pattern, s, r.Kind), on => _config.SetSiteEnabled(r.Pattern, on, r.Kind))).ToList();
        Empty.Visibility = config.Sites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
    }

    private static string Describe(SiteRule rule) => rule.Kind switch
    {
        SiteRuleKind.Regex => Texts.Get("sites.regexDetail"),
        SiteRuleKind.ExactHost => rule.Pattern.Contains('/') ? Texts.Get("sites.exactPath") : Texts.Get("sites.exactHostDetail"),
        _ => rule.Pattern.Contains('/') ? Texts.Get("sites.path") : Texts.Get("sites.withSubdomains"),
    };

    private void NewKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        Pattern.PlaceholderText = NewKind.SelectedIndex == (int)SiteRuleKind.Regex
            ? Texts.Get("sites.regexPlaceholder", @"^mail\.google\.com/.*compose")
            : Texts.Get("sites.placeholder");
        Error.Visibility = Visibility.Collapsed;
    }

    private void Pattern_TextChanged(object sender, TextChangedEventArgs e) => Error.Visibility = Visibility.Collapsed;

    private void Add_Click(object sender, RoutedEventArgs e) => Add();
    private void Pattern_KeyDown(object sender, KeyRoutedEventArgs e) { if (e.Key == Windows.System.VirtualKey.Enter) Add(); }

    private void Add()
    {
        var kind = (SiteRuleKind)NewKind.SelectedIndex;
        string? pattern = kind != SiteRuleKind.Regex ? SiteMatcher.NormalizePattern(Pattern.Text)
            : SiteMatcher.IsValidRegex(Pattern.Text.Trim()) ? Pattern.Text.Trim() : null;
        Error.Text = kind == SiteRuleKind.Regex ? Texts.Get("sites.badRegex") : Texts.Get("sites.badAddress");
        Error.Visibility = pattern is null ? Visibility.Visible : Visibility.Collapsed;
        if (pattern is null || NewState.SelectedIndex < 0) return;
        _config.SetSiteRule(pattern, _states[NewState.SelectedIndex], kind, enable: true);
        Pattern.Text = "";
    }

    private void AddressBar_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AddressBar.SelectedIndex < 0) return;
        var state = AddressBar.SelectedIndex == 0 ? InputState.Unknown : _barStates[AddressBar.SelectedIndex - 1];
        _config.Update(c => c with { AddressBar = state });
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => ((RuleItem)((FrameworkElement)sender).DataContext).Remove();
}
