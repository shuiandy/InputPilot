using CommunityToolkit.WinUI.Controls;
using InputPilot.Core.Config;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputPilot.UI;

public sealed partial class SettingsPage : Page
{
    private static readonly (ShortcutAction Action, string Name, string Detail)[] Actions =
    [
        (ShortcutAction.Chinese, "切到中文", "只改当前程序，离开再回来仍按规则"),
        (ShortcutAction.English, "切到英文", "中文输入法里的英文模式"),
        (ShortcutAction.EnglishKeyboard, "切到英文键盘", "换成英文键盘布局"),
        (ShortcutAction.ToggleEnabled, "暂停或恢复自动切换", "对所有程序和网站生效"),
    ];

    private readonly ConfigStore _config = App.Current.Config;
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        IndicatorChoice.ItemsSource = (string[])["光标旁", "窗口底部", "不显示"];
        Version.Text = $"InputPilot {typeof(App).Assembly.GetName().Version?.ToString(3)}，编译于 {File.GetLastWriteTime(typeof(App).Assembly.Location):yyyy-MM-dd HH:mm}";
        foreach (var (action, name, detail) in Actions)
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
        RestoreSwitch.IsOn = config.RestoreManual;
        IndicatorChoice.SelectedIndex = (int)config.Indicator;
        StartupSwitch.IsOn = Startup.Enabled;
        for (int i = 0; i < Actions.Length; i++)
        {
            var card = (SettingsCard)Shortcuts.Children[i];
            string? keys = config.Shortcuts.FirstOrDefault(s => s.Action == Actions[i].Action)?.Keys;
            ((ShortcutBox)card.Content).Show(keys);
            card.Description = keys is not null && App.Current.Hotkeys.Unavailable.Contains(Actions[i].Action)
                ? "这个组合已被其他程序占用，请换一个" : Actions[i].Detail;
        }
        _loading = false;
    }

    private void Enabled_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { Enabled = EnabledSwitch.IsOn }); }
    private void Restore_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { RestoreManual = RestoreSwitch.IsOn }); }
    private void Startup_Toggled(object sender, RoutedEventArgs e) { if (!_loading) Startup.Enabled = StartupSwitch.IsOn; }

    private void Indicator_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && IndicatorChoice.SelectedIndex >= 0)
            _config.Update(c => c with { Indicator = (IndicatorPosition)IndicatorChoice.SelectedIndex });
    }
}
