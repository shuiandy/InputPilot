using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Interop;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace InputPilot.UI;

public sealed partial class AppsPage : Page
{
    private static readonly string[] DefaultNames = ["恢复上次的状态", "不处理", "中文", "英文", "英文键盘"];
    private readonly ConfigStore _config = App.Current.Config;
    private bool _loading;

    public AppsPage()
    {
        InitializeComponent();
        CurrentState.ItemsSource = Labels.AppStateNames;
        DefaultChoice.ItemsSource = DefaultNames;
        Loaded += (_, _) => { _config.Changed += OnConfig; App.Current.StatusChanged += Refresh; Refresh(); };
        Unloaded += (_, _) => { _config.Changed -= OnConfig; App.Current.StatusChanged -= Refresh; };
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        _loading = true;
        var config = _config.Current;
        PausedBar.IsOpen = !config.Enabled;
        DefaultChoice.SelectedIndex = (int)config.Default;
        var paths = RunningPrograms().ToDictionary(p => p.Process, p => p.Path, StringComparer.OrdinalIgnoreCase);
        Rules.ItemsSource = config.Apps.Select(r => new AppRuleItem(r, _config) { Icon = ProgramIcon.Create(paths.GetValueOrDefault(r.Process)) }).ToList();
        Empty.Visibility = config.Apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var status = App.Current.Status;
        CurrentState.IsEnabled = CurrentPunctuation.IsEnabled = status is not null;
        if (status is not null)
        {
            var context = status.Context;
            CurrentCard.Header = Labels.ProgramName(context.ProcessPath, context.Process);
            CurrentCard.Description = status.Controllable
                ? $"{context.Process}，当前：{Labels.Of(status.State)}"
                : $"{context.Process} 没有响应，可能是以管理员身份运行的，规则对它无效。";
            CurrentCard.HeaderIcon = ProgramIcon.Create(context.ProcessPath);
            var rule = config.App(context.Process);
            CurrentPunctuation.IsChecked = rule?.EnglishPunctuation == true;
            CurrentState.SelectedIndex = rule is null ? -1 : Array.IndexOf(Labels.AppStates, rule.State);
        }
        _loading = false;
    }

    private void CurrentState_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CurrentState.SelectedIndex < 0 || App.Current.Status?.Context is not { } context) return;
        _config.SetAppRule(context.Process, Labels.ProgramName(context.ProcessPath, context.Process), Labels.AppStates[CurrentState.SelectedIndex]);
    }

    private void CurrentPunctuation_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.Status?.Context is { } context)
            _config.SetAppPunctuation(context.Process, Labels.ProgramName(context.ProcessPath, context.Process), CurrentPunctuation.IsChecked == true);
    }

    private void Default_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && DefaultChoice.SelectedIndex >= 0)
            _config.Update(c => c with { Default = (DefaultAction)DefaultChoice.SelectedIndex });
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
        AddMenu.Items.Add(new MenuFlyoutSeparator());
        var browse = new MenuFlyoutItem { Text = "选择 exe 文件…" };
        browse.Click += Browse_Click;
        AddMenu.Items.Add(browse);
    }

    private void Add(string process, string name) => _config.SetAppRule(process, name, Core.Ime.InputState.English);

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { FileTypeFilter = { ".exe" } };
        if (await picker.PickSingleFileAsync() is { } file)
            Add(Path.GetFileName(file.Path), Labels.ProgramName(file.Path, Path.GetFileName(file.Path)));
    }

    private static List<(string Process, string Path)> RunningPrograms()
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
        return [.. found.Select(p => (p.Key, p.Value)).OrderBy(p => Labels.ProgramName(p.Value, p.Key), StringComparer.CurrentCultureIgnoreCase)];
    }
}
