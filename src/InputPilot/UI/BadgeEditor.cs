using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Languages;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InputPilot.UI;

/// <summary>The text and the colors of the indicator for one state, next to what it looks like.</summary>
public sealed partial class BadgeEditor : StackPanel
{
    private readonly ConfigStore _config = App.Current.Config;
    private readonly InputState _state;
    private readonly TextBox _text = new() { Width = 200, MaxLength = 24 };
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly BadgeLook _look;
    private readonly ColorChoice _colors;
    private readonly Button _reset = new() { Content = Texts.Get("badge.reset") };

    public BadgeEditor(InputState state)
    {
        _state = state;
        Spacing = 8;
        string name = Labels.Of(state);

        // Saved while typing, once there is a pause, so that the badge can be seen changing.
        AutomationProperties.SetName(_text, Texts.Get("badge.text", name));
        _text.TextChanged += (_, _) => { _pause.Stop(); _pause.Start(); };
        _text.LostFocus += (_, _) => SaveText();
        _pause.Tick += (_, _) => SaveText();
        Unloaded += (_, _) => SaveText();

        _look = new BadgeLook(state);
        _colors = new ColorChoice(Texts.Get("badge.colors", name), state);
        _colors.Picked += c => SaveColors(c);
        _reset.Click += (_, _) => SaveColors(null);
        AutomationProperties.SetName(_reset, Texts.Get("badge.resetName", name));
        Children.Add(new FlowPanel { Spacing = 12, Children = { _text, _reset, _look } });
        Children.Add(_colors);
    }

    public void Show(AppConfig config)
    {
        // Not while the user types: it would move the caret and break off the input method.
        if (_text.FocusState == FocusState.Unfocused && !_pause.IsEnabled) _text.Text = IndicatorPalette.TextOf(_state, config) ?? "";
        _text.PlaceholderText = Labels.Usual(_state, config.IndicatorContent);
        bool own = IndicatorPalette.HasOwn(_state, config);
        bool dark = ActualTheme == ElementTheme.Default ? SystemTheme.Dark : ActualTheme == ElementTheme.Dark;
        _look.Show(config);
        _colors.Show(config, IndicatorPalette.Of(_state, config, dark), own);
        _reset.Visibility = own ? Visibility.Visible : Visibility.Collapsed;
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
}
