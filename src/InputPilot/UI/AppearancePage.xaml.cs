using CommunityToolkit.WinUI.Controls;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Languages;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputPilot.UI;

public sealed partial class AppearancePage : Page
{
    private readonly (IndicatorPosition Position, string Name)[] _positions =
    [
        (IndicatorPosition.Caret, Texts.Get("position.caret")), (IndicatorPosition.Mouse, Texts.Get("position.mouse")),
        (IndicatorPosition.WindowTop, Texts.Get("position.windowTop")), (IndicatorPosition.WindowCenter, Texts.Get("position.windowCenter")), (IndicatorPosition.BottomCenter, Texts.Get("position.windowBottom")),
        (IndicatorPosition.ScreenTopRight, Texts.Get("position.screenTopRight")), (IndicatorPosition.ScreenBottomRight, Texts.Get("position.screenBottomRight")), (IndicatorPosition.Off, Texts.Get("position.off")),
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
        PositionChoice.ItemsSource = _positions.Select(p => p.Name).ToList();
        SizeChoice.ItemsSource = (string[])[Texts.Get("size.small"), Texts.Get("size.medium"), Texts.Get("size.large")];
        ContentChoice.ItemsSource = Enum.GetValues<IndicatorContent>().Select(c => Labels.Usual(_example, c)).ToList(); // shown by example
        IconChoice.ItemsSource = (string[])[Texts.Get("icon.none"), Texts.Get("icon.original"), Texts.Get("icon.tinted")];
        SchemeChoice.ItemsSource = (string[])[Texts.Get("scheme.colorful"), Texts.Get("scheme.soft"), Texts.Get("scheme.system"), Texts.Get("scheme.light"), Texts.Get("scheme.dark"), Texts.Get("scheme.custom")]; // in the order of IndicatorScheme
        OwnCard.Content = _own = new ColorChoice(Texts.Get("appearance.allColors"), _example);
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
        PositionChoice.SelectedIndex = Array.FindIndex(_positions, p => p.Position == config.Indicator);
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

    private void Position_Changed(object sender, SelectionChangedEventArgs e) => Change(PositionChoice, (c, i) => c with { Indicator = _positions[i].Position });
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
