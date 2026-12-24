using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace InputPilot.UI;

/// <summary>The text and the colors of the indicator for one state. The button shows what it looks like.</summary>
public sealed partial class BadgeEditor : StackPanel
{
    private readonly ConfigStore _config = App.Current.Config;
    private readonly InputState _state;
    private readonly TextBox _text = new() { Width = 200, MaxLength = 24 };
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly Border _look = Look(), _sample = Look();
    private readonly RadioButtons _part = new() { MaxColumns = 2, ItemsSource = (string[])["背景", "文字"], SelectedIndex = 0 };
    private readonly ColorPicker _picker = new() { IsAlphaEnabled = false, IsMoreButtonVisible = true, IsColorChannelTextInputVisible = false };
    private BadgeColors _colors;
    private System.Drawing.Bitmap? _icon; // null when it is not shown
    private bool _tinted;
    private bool _changed, _showing;

    public BadgeEditor(InputState state)
    {
        _state = state;
        Orientation = Orientation.Horizontal;
        Spacing = 8;
        string name = Labels.Of(state);

        // Saved while typing, once there is a pause, so that the badge can be seen changing.
        AutomationProperties.SetName(_text, $"“{name}”的提示文字");
        _text.TextChanged += (_, _) => { _pause.Stop(); _pause.Start(); };
        _text.LostFocus += (_, _) => SaveText();
        _pause.Tick += (_, _) => SaveText();
        Unloaded += (_, _) => SaveText();

        var flyout = new Flyout();
        flyout.Content = Colors();
        flyout.Opening += (_, _) => { Edit(Current(_config.Current)); _changed = false; };
        flyout.Closed += (_, _) => { if (_changed) SaveColors(_colors); };
        var button = new Button { Content = _look, Padding = new Thickness(6, 3, 6, 3), Flyout = flyout };
        AutomationProperties.SetName(button, $"“{name}”的提示颜色");
        Children.Add(_text);
        Children.Add(button);

        UIElement Colors()
        {
            var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var pair in IndicatorPalette.Presets)
            {
                var choice = new Button { Content = "文", Padding = new Thickness(0), Width = 26, Height = 26, FontSize = 12, Background = Brush(pair.Back), Foreground = Brush(pair.Text) };
                AutomationProperties.SetName(choice, $"背景 {IndicatorPalette.Hex(pair.Back)}，文字 {IndicatorPalette.Hex(pair.Text)}");
                choice.Click += (_, _) => { Edit(pair); _changed = true; };
                presets.Children.Add(choice);
            }
            var swap = new Button { Content = "对调背景和文字" };
            swap.Click += (_, _) => { Edit(new BadgeColors(_colors.Text, _colors.Back)); _changed = true; };
            var reset = new Button { Content = "恢复默认" };
            reset.Click += (_, _) => { _changed = false; SaveColors(null); flyout.Hide(); };
            _part.SelectionChanged += (_, _) => Edit(_colors);
            _picker.ColorChanged += (_, e) =>
            {
                if (_showing) return;
                var c = System.Drawing.Color.FromArgb(e.NewColor.R, e.NewColor.G, e.NewColor.B);
                _colors = _part.SelectedIndex == 1 ? _colors with { Text = c } : _colors with { Back = c };
                _changed = true;
                Paint(_sample, _colors);
            };
            _sample.HorizontalAlignment = HorizontalAlignment.Center;
            return new StackPanel
            {
                Spacing = 12,
                Children = { _sample, presets, _part, _picker, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { swap, reset } } },
            };
        }
    }

    public void Show(AppConfig config)
    {
        // Not while the user types: it would move the caret and break off the input method.
        if (_text.FocusState == FocusState.Unfocused && !_pause.IsEnabled) _text.Text = IndicatorPalette.TextOf(_state, config) ?? "";
        _text.PlaceholderText = Labels.Usual(_state, config.IndicatorContent);
        _icon = config.IndicatorIcon ? _icon ?? MethodIcon.Load(_state, 48) : null;
        _tinted = config.IndicatorIconTinted;
        Text(_look).Text = Text(_sample).Text = Labels.Badge(_state, config);
        Paint(_look, Current(config));
    }

    private BadgeColors Current(AppConfig config) => IndicatorPalette.Of(_state, config, SystemTheme.Dark);

    private void Edit(BadgeColors colors)
    {
        _colors = colors;
        var c = _part.SelectedIndex == 1 ? colors.Text : colors.Back;
        _showing = true;
        _picker.Color = Windows.UI.Color.FromArgb(255, c.R, c.G, c.B);
        _showing = false;
        Paint(_sample, colors);
    }

    private void SaveColors(BadgeColors? colors)
    {
        _config.SetIndicatorColors(_state, colors);
        App.Current.PreviewIndicator(_state);
    }

    private void SaveText()
    {
        _pause.Stop();
        if (_text.Text.Trim() == (IndicatorPalette.TextOf(_state, _config.Current) ?? "")) return;
        _config.SetIndicatorText(_state, _text.Text);
        App.Current.PreviewIndicator(_state);
    }

    private static Border Look() => new()
    {
        CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), MinWidth = 26, Height = 26, Padding = new Thickness(6, 0, 6, 0),
        Child = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { new Image { Width = 18, Height = 18 }, new TextBlock { FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center } },
        },
    };

    private static Image Icon(Border look) => (Image)((StackPanel)look.Child).Children[0];
    private static TextBlock Text(Border look) => (TextBlock)((StackPanel)look.Child).Children[1];

    private static BitmapImage ImageOf(System.Drawing.Bitmap icon)
    {
        using var png = new MemoryStream();
        icon.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        png.Position = 0;
        var image = new BitmapImage();
        image.SetSource(png.AsRandomAccessStream());
        return image;
    }

    private void Paint(Border look, BadgeColors colors)
    {
        look.Background = Brush(colors.Back);
        look.BorderBrush = Brush(colors.Border ?? System.Drawing.Color.Transparent);
        Text(look).Foreground = Brush(colors.Text);
        using var tinted = _icon is not null && _tinted ? MethodIcon.Tinted(_icon, colors.Text) : null;
        Icon(look).Source = _icon is null ? null : ImageOf(tinted ?? _icon);
        Icon(look).Visibility = _icon is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static SolidColorBrush Brush(System.Drawing.Color c) => new(Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B));
}
