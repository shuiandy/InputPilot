using CommunityToolkit.WinUI.Controls;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputPilot.UI;

public sealed partial class AppearancePage : Page
{
    private static readonly (IndicatorPosition Position, string Name)[] Positions =
    [
        (IndicatorPosition.Caret, "光标旁"), (IndicatorPosition.Mouse, "鼠标旁"),
        (IndicatorPosition.WindowTop, "窗口顶部"), (IndicatorPosition.WindowCenter, "窗口中间"), (IndicatorPosition.BottomCenter, "窗口底部"),
        (IndicatorPosition.ScreenTopRight, "屏幕右上角"), (IndicatorPosition.ScreenBottomRight, "屏幕右下角"), (IndicatorPosition.Off, "不显示"),
    ];

    private readonly ConfigStore _config = App.Current.Config;
    private readonly InputState _example; // has an icon where there is one
    private readonly ColorChoice _own;
    private bool _loading;

    public AppearancePage()
    {
        InitializeComponent();
        var states = Labels.States;
        _example = states.FirstOrDefault(s => Labels.MethodOf(s) is not null, states.FirstOrDefault(InputState.Chinese));
        PositionChoice.ItemsSource = Positions.Select(p => p.Name).ToList();
        SizeChoice.ItemsSource = (string[])["小", "中", "大"];
        ContentChoice.ItemsSource = Enum.GetValues<IndicatorContent>().Select(c => Labels.Usual(_example, c)).ToList(); // shown by example
        IconChoice.ItemsSource = (string[])["不显示", "原来的颜色", "和文字同色"];
        SchemeChoice.ItemsSource = (string[])["彩色", "柔和", "跟随系统深浅色", "浅色", "深色", "自己选"]; // in the order of IndicatorScheme
        OwnCard.Content = _own = new ColorChoice("所有状态的颜色", _example);
        _own.Picked += c => { _config.SetIndicatorCustom(c); App.Current.PreviewIndicator(_example); };
        foreach (var state in states)
        {
            Preview.Children.Add(new BadgeLook(state));
            Looks.Children.Add(new SettingsCard { Header = Labels.Of(state), Content = new BadgeEditor(state), ContentAlignment = ContentAlignment.Vertical, HorizontalContentAlignment = HorizontalAlignment.Left });
        }
        Loaded += (_, _) => { _config.Changed += OnConfig; ActualThemeChanged += OnTheme; Refresh(); };
        Unloaded += (_, _) => { _config.Changed -= OnConfig; ActualThemeChanged -= OnTheme; };
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(Refresh);
    private void OnTheme(FrameworkElement sender, object args) => Refresh();

    private void Refresh()
    {
        _loading = true;
        var config = _config.Current;
        PositionChoice.SelectedIndex = Array.FindIndex(Positions, p => p.Position == config.Indicator);
        SizeChoice.SelectedIndex = (int)config.IndicatorSize;
        ContentChoice.SelectedIndex = (int)config.IndicatorContent;
        IconChoice.SelectedIndex = !config.IndicatorIcon ? 0 : config.IndicatorIconTinted ? 2 : 1;
        SchemeChoice.SelectedIndex = (int)config.IndicatorScheme;
        AlwaysSwitch.IsOn = config.IndicatorAlways;
        CapsSwitch.IsOn = config.ShowCapsLock;
        _own.Show(config, IndicatorPalette.Custom(config), config.IndicatorScheme == IndicatorScheme.Custom);
        foreach (BadgeLook look in Preview.Children) look.Show(config);
        bool on = config.Indicator != IndicatorPosition.Off;
        foreach (SettingsCard card in Looks.Children)
        {
            card.IsEnabled = on;
            ((BadgeEditor)card.Content).Show(config);
        }
        SizeCard.IsEnabled = ContentCard.IsEnabled = IconCard.IsEnabled = SchemeCard.IsEnabled = OwnCard.IsEnabled = AlwaysCard.IsEnabled = CapsCard.IsEnabled = on;
        _loading = false;
    }

    private void Caps_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { ShowCapsLock = CapsSwitch.IsOn }); }
    private void Always_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { IndicatorAlways = AlwaysSwitch.IsOn }); }

    private void Position_Changed(object sender, SelectionChangedEventArgs e) => Change(PositionChoice, (c, i) => c with { Indicator = Positions[i].Position });
    private void Size_Changed(object sender, SelectionChangedEventArgs e) => Change(SizeChoice, (c, i) => c with { IndicatorSize = (IndicatorSize)i });
    private void Content_Changed(object sender, SelectionChangedEventArgs e) => Change(ContentChoice, (c, i) => c with { IndicatorContent = (IndicatorContent)i });
    private void Icon_Changed(object sender, SelectionChangedEventArgs e) => Change(IconChoice, (c, i) => c with { IndicatorIcon = i > 0, IndicatorIconTinted = i == 2 });
    private void Scheme_Changed(object sender, SelectionChangedEventArgs e) => Change(SchemeChoice, (c, i) => c with { IndicatorScheme = (IndicatorScheme)i });

    private void Change(ComboBox choice, Func<AppConfig, int, AppConfig> change)
    {
        int index = choice.SelectedIndex;
        if (_loading || index < 0) return;
        _config.Update(c => change(c, index));
        App.Current.PreviewIndicator(_example);
    }
}
