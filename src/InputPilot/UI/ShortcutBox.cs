using InputPilot.Core.Config;
using InputPilot.Core.Input;
using InputPilot.Core.Languages;
using InputPilot.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace InputPilot.UI;

/// <summary>Shows a shortcut; click it and press keys, or tap a modifier once or twice, to change it.</summary>
public sealed partial class ShortcutBox : StackPanel
{
    private static ShortcutBox? _active;
    private readonly Button _keys = new() { MinWidth = 140 };
    private readonly Button _clear = new() { Content = new FontIcon { Glyph = "\uE711", FontSize = 12 }, Style = (Style)Application.Current.Resources["SubtleButtonStyle"] };
    private readonly DispatcherTimer _secondTap = new() { Interval = TimeSpan.FromMilliseconds(ModifierTapDetector.PairMs + ModifierTapDetector.TapMs) };
    private readonly ShortcutAction _action;
    private readonly string _name;
    private string? _current;
    private ModifierTap? _tapped;
    private bool _recording;

    public ShortcutBox(ShortcutAction action, string name)
    {
        (_action, _name) = (action, name);
        Orientation = Orientation.Horizontal;
        Spacing = 8;
        Children.Add(_keys);
        Children.Add(_clear);
        AutomationProperties.SetName(_clear, Texts.Get("shortcut.clearName", name));
        ToolTipService.SetToolTip(_clear, Texts.Get("shortcut.clear"));
        _keys.Click += (_, _) => { if (!_recording) Record(true); };
        _keys.PreviewKeyDown += OnKeyDown;
        _keys.PreviewKeyUp += (_, e) => e.Handled = _recording; // Space released would click the button again
        _keys.LostFocus += (_, _) => Record(false);
        _secondTap.Tick += (_, _) => { if (_tapped is { } tap) Save(tap.ToString()); };
        _clear.Click += (_, _) => App.Current.Config.SetShortcut(_action, null);
        Unloaded += (_, _) => Record(false);
    }

    public void Show(string? keys)
    {
        _current = keys;
        if (!_recording) ShowCurrent();
        // Hidden but still taking up space, so the buttons in a column stay aligned.
        _clear.Opacity = keys is null ? 0 : 1;
        _clear.IsEnabled = keys is not null;
    }

    private void ShowCurrent() => SetText(_current is null ? Texts.Get("shortcut.set") : Labels.Keys(_current));

    private void SetText(string text)
    {
        _keys.Content = text;
        AutomationProperties.SetName(_keys, Texts.Get("shortcut.name", _name, text));
    }

    private void Record(bool on)
    {
        if (on == _recording) return;
        _recording = on;
        _tapped = null;
        _secondTap.Stop();
        var hotkeys = App.Current.Hotkeys;
        if (on)
        {
            if (_active is not null && !ReferenceEquals(_active, this)) _active.Record(false);
            _active = this;
            hotkeys.Tapped += OnTap;
            hotkeys.Suspended = true;
        }
        else
        {
            hotkeys.Tapped -= OnTap;
            if (ReferenceEquals(_active, this)) { _active = null; hotkeys.Suspended = false; }
        }
        if (on) SetText(Texts.Get("shortcut.press")); else ShowCurrent();
    }

    private void Save(string keys)
    {
        Record(false);
        App.Current.Config.SetShortcut(_action, keys);
    }

    private void OnTap(ModifierTap tap) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_recording) return;
        if (tap.Twice) { Save(tap.ToString()); return; }
        _tapped = tap;
        _secondTap.Stop();
        _secondTap.Start(); // it may become a double tap
        SetText(Labels.Keys(tap.ToString()));
    });

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!_recording) return;
        e.Handled = true;
        if (e.Key == VirtualKey.Escape) { Record(false); return; }
        if (e.Key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.LeftMenu or VirtualKey.RightMenu) return;
        // With a Chinese IME on, the key arrives as "processed by the IME"; the original key is kept separately.
        var key = (int)e.Key == 0xE5 ? e.OriginalKey : e.Key;
        var combo = new KeyCombo(Down(VirtualKey.Control), Down(VirtualKey.Menu), Down(VirtualKey.Shift), (int)key);
        if (key == VirtualKey.F24 && !combo.IsValid) return; // sent by HotkeyListener during a tap, see KeyboardHook.SendMask
        _tapped = null;
        _secondTap.Stop();
        if (!combo.IsValid) { SetText(Texts.Get("shortcut.tooFew")); return; }
        Save(combo.ToString());
    }

    private static bool Down(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
