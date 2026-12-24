using InputPilot.Core.Browser;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace InputPilot.UI;

public sealed partial class SitesPage : Page
{
    private readonly ConfigStore _config = App.Current.Config;
    private bool _loading;

    public SitesPage()
    {
        InitializeComponent();
        NewState.ItemsSource = Labels.StateNames;
        NewState.SelectedIndex = 1;
        AddressBar.ItemsSource = (string[])["不单独处理", .. Labels.StateNames];
        if (App.Current.Status?.Context.Site is { } site) Pattern.Text = SiteMatcher.Host(site);
        Loaded += (_, _) => { _config.Changed += OnConfig; Refresh(); };
        Unloaded += (_, _) => _config.Changed -= OnConfig;
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        _loading = true;
        var config = _config.Current;
        AddressBar.SelectedIndex = Array.IndexOf(Labels.States, config.AddressBar) + 1;
        Rules.ItemsSource = config.Sites.Select(r => new RuleItem(r.Pattern, r.Pattern,
            r.Pattern.Contains('/') ? "只匹配这个路径" : "包括子域名", r.State, s => _config.SetSiteRule(r.Pattern, s))).ToList();
        Empty.Visibility = config.Sites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Add();
    private void Pattern_KeyDown(object sender, KeyRoutedEventArgs e) { if (e.Key == Windows.System.VirtualKey.Enter) Add(); }

    private void Add()
    {
        string? pattern = SiteMatcher.NormalizePattern(Pattern.Text);
        Error.Visibility = pattern is null ? Visibility.Visible : Visibility.Collapsed;
        if (pattern is null) return;
        _config.SetSiteRule(pattern, Labels.States[NewState.SelectedIndex]);
        Pattern.Text = "";
    }

    private void AddressBar_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AddressBar.SelectedIndex < 0) return;
        var state = AddressBar.SelectedIndex == 0 ? InputState.Unknown : Labels.States[AddressBar.SelectedIndex - 1];
        _config.Update(c => c with { AddressBar = state });
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => ((RuleItem)((FrameworkElement)sender).DataContext).Remove();
}
