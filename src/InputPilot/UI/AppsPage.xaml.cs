using InputPilot.Core.Admin;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Interop;
using InputPilot.Core.Languages;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace InputPilot.UI;

public sealed partial class AppsPage : Page
{
    private readonly ConfigStore _config = App.Current.Config;
    private IReadOnlyList<Core.Ime.InputState> _currentStates = [], _defaultStates = [];
    private bool _loading;

    public AppsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { _config.Changed += OnConfig; App.Current.StatusChanged += RefreshCurrent; RefreshConfig(); };
        Unloaded += (_, _) => { _config.Changed -= OnConfig; App.Current.StatusChanged -= RefreshCurrent; };
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(RefreshConfig);

    private void RefreshConfig()
    {
        _loading = true;
        var config = _config.Current;
        PausedBar.IsOpen = !config.Enabled;
        _defaultStates = Labels.StatesWith(config.DefaultState ?? Core.Ime.InputState.Unknown);
        DefaultChoice.ItemsSource = (string[])[Texts.Get("apps.restoreLast"), Texts.Get("apps.keep"), .. Labels.Names(_defaultStates)];
        DefaultChoice.SelectedIndex = config.DefaultState is { } fixedState ? 2 + _defaultStates.ToList().IndexOf(fixedState)
            : config.Default == DefaultAction.RestoreLast ? 0 : 1;
        var paths = RunningProgramPaths();
        Rules.ItemsSource = config.Apps.Select(r => new AppRuleItem(r, _config) { Icon = ProgramIcon.Create(paths.GetValueOrDefault(r.Process)) }).ToList();
        Empty.Visibility = config.Apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        RefreshCurrent();
    }

    private void RefreshCurrent()
    {
        bool wasLoading = _loading;
        _loading = true;
        try
        {
            var config = _config.Current;
            var status = App.Current.Status;
            CurrentState.IsEnabled = CurrentPunctuation.IsEnabled = CurrentHideIndicator.IsEnabled = status is not null;
            if (status is not null)
            {
                var context = status.Context;
                CurrentCard.Header = Labels.ProgramName(context.ProcessPath, context.Process);
                CurrentCard.Description = status.Controllable
                    ? Texts.Get("apps.status", context.Process, Labels.Of(status.State))
                    : AdminMode.Active ? Texts.Get("apps.noAnswerAdmin", context.Process) : Texts.Get("apps.noAnswer", context.Process);
                CurrentCard.HeaderIcon = ProgramIcon.Create(context.ProcessPath);
                var rule = config.App(context.Process);
                CurrentPunctuation.IsChecked = rule?.EnglishPunctuation == true;
                CurrentHideIndicator.IsChecked = rule?.HideIndicator == true;
                _currentStates = Labels.StatesWith(rule?.State ?? Core.Ime.InputState.Unknown, optional: true);
                CurrentState.ItemsSource = Labels.Names(_currentStates);
                CurrentState.SelectedIndex = rule is null ? -1 : _currentStates.ToList().IndexOf(rule.State);
            }
        }
        finally { _loading = wasLoading; }
    }

    private void CurrentState_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CurrentState.SelectedIndex < 0 || App.Current.Status?.Context is not { } context) return;
        _config.SetAppRule(context.Process, Labels.ProgramName(context.ProcessPath, context.Process), _currentStates[CurrentState.SelectedIndex]);
    }

    private void CurrentPunctuation_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.Status?.Context is { } context)
            _config.SetAppPunctuation(context.Process, Labels.ProgramName(context.ProcessPath, context.Process), CurrentPunctuation.IsChecked == true);
    }

    private void CurrentHideIndicator_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.Status?.Context is { } context)
            _config.SetAppIndicator(context.Process, Labels.ProgramName(context.ProcessPath, context.Process), CurrentHideIndicator.IsChecked == true);
    }

    private void Default_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && DefaultChoice.SelectedIndex >= 0)
            _config.Update(c => DefaultChoice.SelectedIndex < 2 ? c with { Default = (DefaultAction)DefaultChoice.SelectedIndex }
                : c.WithDefaultState(_defaultStates[DefaultChoice.SelectedIndex - 2]));
    }

    private void Resume_Click(object sender, RoutedEventArgs e) => _config.Update(c => c with { Enabled = true });
    private void Remove_Click(object sender, RoutedEventArgs e) => ((RuleItem)((FrameworkElement)sender).DataContext).Remove();

    private void AddMenu_Opening(object? sender, object e)
    {
        AddMenu.Items.Clear();
        var known = _config.Current.Apps.Select(r => r.Process).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (process, path) in RunningPrograms().Where(p => !known.Contains(p.Process)))
        {
            string name = Labels.ProgramName(path, process);
            var item = new MenuFlyoutItem { Text = name, Icon = ProgramIcon.Create(path) };
            item.Click += (_, _) => Add(process, name);
            AddMenu.Items.Add(item);
        }
        if (AddMenu.Items.Count > 0) AddMenu.Items.Add(new MenuFlyoutSeparator());
        var browse = new MenuFlyoutItem { Text = Texts.Get("apps.browse") };
        browse.Click += Browse_Click;
        AddMenu.Items.Add(browse);
    }

    private void Add(string process, string name) => _config.SetAppRule(process, name, Labels.Suggested(Core.Ime.InputState.English));

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { FileTypeFilter = { ".exe" } };
            if (await picker.PickSingleFileAsync() is { } file)
                Add(Path.GetFileName(file.Path), Labels.ProgramName(file.Path, Path.GetFileName(file.Path)));
        }
        catch (Exception ex) { Log.Write("UI", ex); }
    }

    private static Dictionary<string, string> RunningProgramPaths()
    {
        var resolver = new ContextResolver(browser: null);
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Native.EnumWindows((hwnd, _) =>
        {
            if (Native.IsWindowVisible(hwnd) && Native.WindowText(hwnd).Length > 0
                && resolver.Resolve(hwnd) is { ProcessPath: { } path } context
                && !context.Process.Equals("TextInputHost.exe", StringComparison.OrdinalIgnoreCase)
                && !context.Process.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                found.TryAdd(context.Process, path);
            return true;
        }, 0);
        return found;
    }

    private static List<(string Process, string Path)> RunningPrograms() =>
        [.. RunningProgramPaths().Select(p => (p.Key, p.Value)).OrderBy(p => Labels.ProgramName(p.Value, p.Key), StringComparer.CurrentCultureIgnoreCase)];
}
