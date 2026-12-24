using InputPilot.Core.Config;
using InputPilot.Core.Languages;
using InputPilot.Core.Terminal;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace InputPilot.UI;

public sealed partial class TerminalPage : Page
{
    private static readonly HashSet<string> Shells = new(StringComparer.OrdinalIgnoreCase) { "pwsh", "powershell", "cmd", "bash", "zsh", "fish", "nu" };
    private readonly ConfigStore _config = App.Current.Config;
    private readonly IReadOnlyList<Core.Ime.InputState> _states = Labels.States;

    public TerminalPage()
    {
        InitializeComponent();
        NewState.ItemsSource = Labels.Names(_states);
        NewState.SelectedIndex = _states.Count > 0 ? 0 : -1;
        Loaded += (_, _) => { _config.Changed += OnConfig; Refresh(); };
        Unloaded += (_, _) => _config.Changed -= OnConfig;
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        var rules = _config.Current.Terminal;
        Rules.ItemsSource = rules.Select(r => new SwitchableRuleItem(r.Program,
            Shells.Contains(r.Program) ? Texts.Get("terminal.shellDetail") : Texts.Get("terminal.programDetail"), r.State, r.Enabled,
            s => _config.SetTerminalRule(r.Program, s), on => _config.SetTerminalEnabled(r.Program, on))).ToList();
        Empty.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RunningMenu_Opening(object? sender, object e)
    {
        RunningMenu.Items.Clear();
        RunningMenu.Items.Add(new MenuFlyoutItem { Text = Texts.Get("terminal.searching"), IsEnabled = false });
        var known = _config.Current.Terminal.Select(r => r.Program).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var running = (await Task.Run(TerminalReader.Running)).Where(p => !known.Contains(p)).ToList();
        RunningMenu.Items.Clear();
        foreach (string program in running)
        {
            var item = new MenuFlyoutItem { Text = program };
            item.Click += (_, _) => Program.Text = program;
            RunningMenu.Items.Add(item);
        }
        if (running.Count == 0) RunningMenu.Items.Add(new MenuFlyoutItem { Text = Texts.Get("terminal.noneRunning"), IsEnabled = false });
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Add();
    private void Program_KeyDown(object sender, KeyRoutedEventArgs e) { if (e.Key == Windows.System.VirtualKey.Enter) Add(); }

    private void Add()
    {
        string name = ProgramFinder.Plain(Program.Text.Trim());
        bool valid = name.Length > 0 && !name.Any(c => c is ' ' or '\\' or '/' or '"');
        Error.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
        if (!valid || NewState.SelectedIndex < 0) return;
        _config.SetTerminalRule(name, _states[NewState.SelectedIndex]);
        Program.Text = "";
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => ((RuleItem)((FrameworkElement)sender).DataContext).Remove();
}
