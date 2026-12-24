using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Languages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InputPilot.UI;

/// <summary>A row of ready-made colors to click on, and a button for any other.</summary>
public sealed partial class ColorChoice : FlowPanel
{
    private readonly List<(BadgeColors Colors, Border Ring)> _presets = [];
    private readonly BadgeLook _sample;
    private readonly RadioButtons _part = new() { MaxColumns = 2, ItemsSource = (string[])[Texts.Get("color.background"), Texts.Get("color.text")], SelectedIndex = 0 };
    private readonly ColorPicker _picker = new() { IsAlphaEnabled = false, IsMoreButtonVisible = true, IsColorChannelTextInputVisible = false };
    private AppConfig _config = new();
    private BadgeColors _saved, _colors;
    private bool _showing;

    /// <param name="name">What the colors are for, read out by a screen reader.</param>
    /// <param name="sample">The state that shows what the colors look like.</param>
    public ColorChoice(string name, InputState sample)
    {
        Spacing = 2;
        foreach (var pair in IndicatorPalette.Presets)
        {
            var button = new Button
            {
                Content = Texts.Get("color.sample"), Padding = new Thickness(0), Width = 26, Height = 26, FontSize = 12,
                Background = BadgeLook.Brush(pair.Back), Foreground = BadgeLook.Brush(pair.Text),
            };
            foreach (string look in new[] { "PointerOver", "Pressed" }) // else the color disappears under the mouse
            {
                button.Resources["ButtonBackground" + look] = button.Background;
                button.Resources["ButtonForeground" + look] = button.Foreground;
            }
            AutomationProperties.SetName(button, Texts.Get("color.preset", name, IndicatorPalette.Hex(pair.Back), IndicatorPalette.Hex(pair.Text)));
            button.Click += (_, _) => Picked?.Invoke(pair);
            var ring = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(7), Padding = new Thickness(1), Child = button };
            _presets.Add((pair, ring));
            Children.Add(ring);
        }

        _sample = new BadgeLook(sample) { HorizontalAlignment = HorizontalAlignment.Center };
        var swap = new Button { Content = Texts.Get("color.swap") };
        swap.Click += (_, _) => Edit(new BadgeColors(_colors.Text, _colors.Back));
        _part.SelectionChanged += (_, _) => Edit(_colors);
        _picker.ColorChanged += (_, e) =>
        {
            if (_showing) return;
            var c = System.Drawing.Color.FromArgb(e.NewColor.R, e.NewColor.G, e.NewColor.B);
            _colors = _part.SelectedIndex == 1 ? _colors with { Text = c } : _colors with { Back = c };
            _sample.Show(_config, _colors);
        };
        var flyout = new Flyout { Content = new StackPanel { Spacing = 12, Children = { _sample, _part, _picker, swap } } };
        flyout.Opening += (_, _) => Edit(_saved);
        flyout.Closed += (_, _) => { if (!Same(_colors, _saved)) Picked?.Invoke(_colors); };
        var more = new Button { Content = Texts.Get("color.more"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Flyout = flyout };
        AutomationProperties.SetName(more, Texts.Get("color.moreName", name));
        Children.Add(more);
    }

    public event Action<BadgeColors>? Picked;

    /// <param name="chosen">Whether these colors were picked here; only then one of the ready-made ones is marked.</param>
    public void Show(AppConfig config, BadgeColors colors, bool chosen)
    {
        (_config, _saved) = (config, colors);
        var mark = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        foreach (var (pair, ring) in _presets) ring.BorderBrush = chosen && Same(pair, colors) ? mark : null;
    }

    private void Edit(BadgeColors colors)
    {
        _colors = colors;
        var c = _part.SelectedIndex == 1 ? colors.Text : colors.Back;
        _showing = true;
        _picker.Color = Windows.UI.Color.FromArgb(255, c.R, c.G, c.B);
        _showing = false;
        _sample.Show(_config, colors);
    }

    private static bool Same(BadgeColors a, BadgeColors b) => a.Back.ToArgb() == b.Back.ToArgb() && a.Text.ToArgb() == b.Text.ToArgb();
}
