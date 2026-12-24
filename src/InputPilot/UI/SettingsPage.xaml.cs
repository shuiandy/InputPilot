using CommunityToolkit.WinUI.Controls;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace InputPilot.UI;

public sealed partial class SettingsPage : Page
{
    private readonly ConfigStore _config = App.Current.Config;
    private readonly IReadOnlyList<InputState> _states = Labels.States;
    private readonly (ShortcutAction Action, string Name, string Detail)[] _actions;
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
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

    private void CycleMenu_Opening(object? sender, object e)
    {
        CycleMenu.Items.Clear();
        foreach (var state in InputStates.CycleOptions(_states, _config.Current.Cycle))
        {
            var item = new ToggleMenuFlyoutItem { Text = Labels.Of(state), IsChecked = _config.Current.Cycle.Contains(state) };
            item.Click += (_, _) => _config.Update(c => c with { Cycle = InputStates.ChangeCycle(c.Cycle, state, item.IsChecked) });
            CycleMenu.Items.Add(item);
        }
    }

    private void Enabled_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { Enabled = EnabledSwitch.IsOn }); }
    private void Restore_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { RestoreManual = RestoreSwitch.IsOn }); }
    private void Startup_Toggled(object sender, RoutedEventArgs e) { if (!_loading) Startup.Enabled = StartupSwitch.IsOn; }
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
        {
            string? field = null;
            Report(() => _config.Import(file.Path, out field), "已导入。原来的设置保存为 config.json.before-import。", "设置文件无效，没有改动任何设置。");
            if (!string.IsNullOrEmpty(field)) BackupResult.Message += $" 请检查 {field}。";
        }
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
