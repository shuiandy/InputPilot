using CommunityToolkit.WinUI.Controls;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;

namespace InputPilot.UI;

public sealed partial class SettingsPage : Page
{
    private static readonly (IndicatorPosition Position, string Name)[] Positions =
    [
        (IndicatorPosition.Caret, "光标旁"), (IndicatorPosition.Mouse, "鼠标旁"),
        (IndicatorPosition.WindowTop, "窗口顶部"), (IndicatorPosition.WindowCenter, "窗口中间"), (IndicatorPosition.BottomCenter, "窗口底部"),
        (IndicatorPosition.ScreenTopRight, "屏幕右上角"), (IndicatorPosition.ScreenBottomRight, "屏幕右下角"), (IndicatorPosition.Off, "不显示"),
    ];

    private readonly ConfigStore _config = App.Current.Config;
    private readonly IReadOnlyList<InputState> _states = Labels.States;
    private readonly IReadOnlyList<InputState> _colored = [.. Labels.States.Select(s => s.General()).Distinct()]; // the badge does not name the method
    private readonly (ShortcutAction Action, string Name, string Detail)[] _actions;
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        IndicatorChoice.ItemsSource = Positions.Select(p => p.Name).ToList();
        SizeChoice.ItemsSource = (string[])["小", "中", "大"];
        Version.Text = $"InputPilot {typeof(App).Assembly.GetName().Version?.ToString(3)}，编译于 {File.GetLastWriteTime(typeof(App).Assembly.Location):yyyy-MM-dd HH:mm}";
        _actions =
        [
            .. _states.Select(s => ((ShortcutAction)(int)s, "切到" + Labels.Of(s), s.General() switch
            {
                InputState.Chinese => "只改当前程序，离开再回来仍按规则",
                InputState.English => "同一个输入法里的英文模式",
                _ => "换成这个键盘",
            })),
            (ShortcutAction.Cycle, "轮换", "在下面选中的状态之间依次切换"),
            (ShortcutAction.ToggleEnabled, "暂停或恢复自动切换", "对所有程序和网站生效"),
        ];
        foreach (var (action, name, detail) in _actions)
            Shortcuts.Children.Add(new SettingsCard { Header = name, Description = detail, Content = new ShortcutBox(action, name) });
        foreach (var state in _colored) Colors.Children.Add(ColorButton(state));
        var hotkeys = App.Current.Hotkeys;
        Loaded += (_, _) => { _config.Changed += OnConfig; hotkeys.Registered += OnConfig; Refresh(); };
        Unloaded += (_, _) => { _config.Changed -= OnConfig; hotkeys.Registered -= OnConfig; };
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        _loading = true;
        var config = _config.Current;
        EnabledSwitch.IsOn = config.Enabled;
        DetectedCard.Description = Labels.Detected() is { Length: > 0 } found ? found : "没有找到，请在 Windows 设置的“语言和区域”里添加";
        RestoreSwitch.IsOn = config.RestoreManual;
        StartupSwitch.IsOn = Startup.Enabled;
        IndicatorChoice.SelectedIndex = Array.FindIndex(Positions, p => p.Position == config.Indicator);
        SizeChoice.SelectedIndex = (int)config.IndicatorSize;
        AlwaysSwitch.IsOn = config.IndicatorAlways;
        CapsSwitch.IsOn = config.ShowCapsLock;
        SizeCard.IsEnabled = ColorCard.IsEnabled = AlwaysCard.IsEnabled = CapsCard.IsEnabled = config.Indicator != IndicatorPosition.Off;
        for (int i = 0; i < _colored.Count; i++) ((Button)Colors.Children[i]).Background = Brush(_colored[i], config);
        CycleButton.Content = config.Cycle.Count == 0 ? "没有选择" : string.Join("、", Labels.Names(config.Cycle));
        for (int i = 0; i < _actions.Length; i++)
        {
            var card = (SettingsCard)Shortcuts.Children[i];
            string? keys = config.Shortcuts.FirstOrDefault(s => s.Action == _actions[i].Action)?.Keys;
            ((ShortcutBox)card.Content).Show(keys);
            card.Description = keys is not null && App.Current.Hotkeys.Unavailable.Contains(_actions[i].Action)
                ? "这个组合已被其他程序占用，请换一个" : _actions[i].Detail;
        }
        _loading = false;
    }

    private static SolidColorBrush Brush(InputState state, AppConfig config)
    {
        var c = Labels.ColorOf(state, config);
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, c.R, c.G, c.B));
    }

    private Button ColorButton(InputState state)
    {
        var picker = new ColorPicker { IsAlphaEnabled = false, IsMoreButtonVisible = true, IsColorChannelTextInputVisible = false };
        var reset = new Button { Content = "恢复默认", Margin = new Thickness(0, 8, 0, 0) };
        var flyout = new Flyout { Content = new StackPanel { Children = { picker, reset } } };
        bool chosen = false;
        void Save(string? color)
        {
            _config.Update(c => c with { IndicatorColors = [.. c.IndicatorColors.Where(x => x.State != state), .. color is null ? Array.Empty<StateColor>() : [new StateColor(state, color)]] });
            App.Current.PreviewIndicator(state);
        }
        flyout.Opening += (_, _) => { picker.Color = Brush(state, _config.Current).Color; chosen = false; };
        picker.ColorChanged += (_, _) => chosen = true;
        flyout.Closed += (_, _) => { if (chosen) Save($"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}"); };
        reset.Click += (_, _) => { chosen = false; Save(null); flyout.Hide(); };
        var button = new Button { Content = Labels.Short(state), MinWidth = 40, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), Flyout = flyout };
        AutomationProperties.SetName(button, $"“{Labels.Short(state)}”的颜色");
        return button;
    }

    private void CycleMenu_Opening(object? sender, object e)
    {
        CycleMenu.Items.Clear();
        foreach (var state in _states)
        {
            var item = new ToggleMenuFlyoutItem { Text = Labels.Of(state), IsChecked = _config.Current.Cycle.Contains(state) };
            item.Click += (_, _) => _config.Update(c => c with { Cycle = [.. _states.Where(s => s == state ? item.IsChecked : c.Cycle.Contains(s))] });
            CycleMenu.Items.Add(item);
        }
    }

    private void Enabled_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { Enabled = EnabledSwitch.IsOn }); }
    private void Restore_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { RestoreManual = RestoreSwitch.IsOn }); }
    private void Startup_Toggled(object sender, RoutedEventArgs e) { if (!_loading) Startup.Enabled = StartupSwitch.IsOn; }
    private void Caps_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { ShowCapsLock = CapsSwitch.IsOn }); }
    private void Always_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { IndicatorAlways = AlwaysSwitch.IsOn }); }

    private void Indicator_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || IndicatorChoice.SelectedIndex < 0) return;
        _config.Update(c => c with { Indicator = Positions[IndicatorChoice.SelectedIndex].Position });
        App.Current.PreviewIndicator(InputState.Chinese);
    }

    private void Size_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SizeChoice.SelectedIndex < 0) return;
        _config.Update(c => c with { IndicatorSize = (IndicatorSize)SizeChoice.SelectedIndex });
        App.Current.PreviewIndicator(InputState.Chinese);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { SuggestedFileName = $"InputPilot-{DateTime.Now:yyyy-MM-dd}", DefaultFileExtension = ".json" };
        picker.FileTypeChoices.Add("InputPilot 设置", [".json"]);
        if (await picker.PickSaveFileAsync() is { } file)
            Report(() => { _config.Export(file.Path); return true; }, "已导出到 " + file.Path, "");
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { FileTypeFilter = { ".json" } };
        if (await picker.PickSingleFileAsync() is { } file)
            Report(() => _config.Import(file.Path), "已导入。原来的设置保存为 config.json.before-import。", "这不是 InputPilot 的设置文件，没有改动任何设置。");
    }

    private void Report(Func<bool> work, string success, string refused)
    {
        try
        {
            bool ok = work();
            (BackupResult.Severity, BackupResult.Message) = ok ? (InfoBarSeverity.Success, success) : (InfoBarSeverity.Error, refused);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            (BackupResult.Severity, BackupResult.Message) = (InfoBarSeverity.Error, error.Message);
        }
        BackupResult.IsOpen = true;
    }
}
