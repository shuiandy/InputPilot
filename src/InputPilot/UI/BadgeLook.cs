using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace InputPilot.UI;

/// <summary>A picture of the indicator for one state.</summary>
public sealed partial class BadgeLook : UserControl
{
    private readonly InputState _state;
    private readonly Image _image = new() { Width = 18, Height = 18 };
    private readonly TextBlock _text = new() { FontSize = 13, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _badge;
    private System.Drawing.Bitmap? _icon; // null when it is not shown

    public BadgeLook(InputState state)
    {
        _state = state;
        VerticalAlignment = VerticalAlignment.Center;
        Unloaded += (_, _) => { _icon?.Dispose(); _icon = null; };
        Content = _badge = new Border
        {
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), MinWidth = 26, Height = 26, Padding = new Thickness(6, 0, 6, 0),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, HorizontalAlignment = HorizontalAlignment.Center, Children = { _image, _text } },
        };
    }

    /// <param name="colors">Null shows those from the settings.</param>
    public void Show(AppConfig config, BadgeColors? colors = null)
    {
        bool dark = ActualTheme == ElementTheme.Default ? SystemTheme.Dark : ActualTheme == ElementTheme.Dark;
        var (back, ink) = colors ?? IndicatorPalette.Of(_state, config, dark);
        if (!config.IndicatorIcon) { _icon?.Dispose(); _icon = null; }
        else _icon ??= MethodIcon.Load(_state, 48);
        using var tinted = _icon is not null && config.IndicatorIconTinted ? MethodIcon.Tinted(_icon, ink) : null;
        _image.Source = _icon is null ? null : ImageOf(tinted ?? _icon);
        _image.Visibility = _icon is null ? Visibility.Collapsed : Visibility.Visible;
        _text.Text = Labels.Badge(_state, config);
        _text.Foreground = Brush(ink);
        _badge.Background = Brush(back);
        _badge.BorderBrush = Brush(new BadgeColors(back, ink).Border ?? System.Drawing.Color.Transparent);
    }

    public static SolidColorBrush Brush(System.Drawing.Color c) => new(Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B));

    private static BitmapImage ImageOf(System.Drawing.Bitmap icon)
    {
        using var png = new MemoryStream();
        icon.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        png.Position = 0;
        var image = new BitmapImage();
        image.SetSource(png.AsRandomAccessStream());
        return image;
    }
}
