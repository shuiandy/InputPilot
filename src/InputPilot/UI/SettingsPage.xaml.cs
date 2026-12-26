using CommunityToolkit.WinUI.Controls;
using InputPilot.Core.Admin;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using InputPilot.Core.Languages;
using InputPilot.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace InputPilot.UI;

public sealed partial class SettingsPage : Page
{
    private readonly ConfigStore _config = App.Current.Config;
    private readonly IReadOnlyList<InputState> _states = Labels.States;
    private readonly (ShortcutAction Action, string Name)[] _actions;
    private bool _loading, _switchingAdmin;

    public SettingsPage()
    {
        InitializeComponent();
        Version.Text = Texts.Get("settings.version", typeof(App).Assembly.GetName().Version?.ToString(3));
        LanguageChoice.ItemsSource = Texts.Available.Select(l => l.Name).Prepend(Texts.Get("settings.languageSystem")).ToList();
        _actions =
        [
            .. _states.Select(s => ((ShortcutAction)(int)s, Texts.Get("shortcut.switchTo", Labels.Of(s)))),
            (ShortcutAction.Cycle, Texts.Get("shortcut.cycle")),
            (ShortcutAction.ToggleEnabled, Texts.Get("shortcut.toggle")),
        ];
        foreach (var (action, name) in _actions)
            Shortcuts.Children.Add(new SettingsCard { Header = name, Content = new ShortcutBox(action, name) });
        var hotkeys = App.Current.Hotkeys;
        Loaded += (_, _) => { _config.Changed += OnConfig; hotkeys.Registered += OnConfig; App.Current.Updates.Changed += OnConfig; Refresh(); };
        Unloaded += (_, _) => { _config.Changed -= OnConfig; hotkeys.Registered -= OnConfig; App.Current.Updates.Changed -= OnConfig; };
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(Refresh);

    private void Refresh()
    {
        _loading = true;
        var config = _config.Current;
        EnabledSwitch.IsOn = config.Enabled;
        DetectedCard.Description = Labels.Detected() is { Length: > 0 } found ? found : Texts.Get("settings.noneDetected");
        RestoreSwitch.IsOn = config.RestoreManual;
        StartupSwitch.IsOn = Startup.Enabled;
        AdminSwitch.IsOn = AdminMode.Active;
        AdminSwitch.IsEnabled = Services.AdminSwitch.Available && !_switchingAdmin;
        AdminCard.Description = Services.AdminSwitch.Available ? Texts.Get("settings.adminDetail") : Texts.Get("settings.adminUnavailable");
        UpdateSwitch.IsOn = config.AutoUpdate;
        ShowUpdate(App.Current.Updates.Status);
        LanguageChoice.SelectedIndex = 1 + Texts.Available.ToList().FindIndex(l => l.Code.Equals(config.Language, StringComparison.OrdinalIgnoreCase));
        CycleButton.Content = config.Cycle.Count == 0 ? Texts.Get("settings.cycleNone") : Texts.List(Labels.Names(config.Cycle));
        for (int i = 0; i < _actions.Length; i++)
        {
            var card = (SettingsCard)Shortcuts.Children[i];
            string? keys = config.Shortcuts.FirstOrDefault(s => s.Action == _actions[i].Action)?.Keys;
            ((ShortcutBox)card.Content).Show(keys);
            card.Description = keys is not null && App.Current.Hotkeys.Unavailable.Contains(_actions[i].Action)
                ? Texts.Get("shortcut.taken") : _actions[i].Action == ShortcutAction.Cycle ? Texts.Get("shortcut.cycleDetail") : null!;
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

    private async void Admin_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _switchingAdmin) return;
        bool on = AdminSwitch.IsOn;
        _switchingAdmin = true;
        AdminSwitch.IsEnabled = false;
        // Not on this thread: turning it on waits for the answer to the UAC prompt.
        bool leave = await Task.Run(() => on ? UpdateInstall.LaunchElevated(minimized: false) : Services.AdminSwitch.TurnOff());
        _switchingAdmin = false;
        if (leave) App.Current.Quit(); // the other copy takes over
        else Refresh();
    }

    private void Update_Toggled(object sender, RoutedEventArgs e) { if (!_loading) _config.Update(c => c with { AutoUpdate = UpdateSwitch.IsOn }); }

    private void ShowUpdate(UpdateStatus update)
    {
        UpdateCard.Description = update.Step switch
        {
            UpdateStep.Checking => Texts.Get("update.checking"),
            UpdateStep.Downloading => Texts.Get("update.downloading", update.Version),
            UpdateStep.Ready => Texts.Get("update.ready", update.Version),
            UpdateStep.Current => Texts.Get("update.current"),
            UpdateStep.Rejected => Texts.Get("update.rejected"),
            UpdateStep.Failed => Texts.Get("update.failed"),
            UpdateStep.NotSupported => Texts.Get("update.notSupported"),
            _ => update.RolledBack is { } version ? Texts.Get("update.rolledBack", version) : Texts.Get("update.never"),
        };
        UpdateButton.Content = update.Step == UpdateStep.Ready ? Texts.Get("update.restart") : Texts.Get("update.check");
        UpdateButton.IsEnabled = update.Step is not (UpdateStep.Checking or UpdateStep.Downloading or UpdateStep.NotSupported);
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.Updates.Status.Step == UpdateStep.Ready) App.Current.InstallUpdate(minimized: false);
        else await App.Current.Updates.CheckAsync();
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        int index = LanguageChoice.SelectedIndex;
        if (!_loading && index >= 0) _config.Update(c => c with { Language = index == 0 ? "" : Texts.Available[index - 1].Code });
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { SuggestedFileName = $"InputPilot-{DateTime.Now:yyyy-MM-dd}", DefaultFileExtension = ".json" };
            picker.FileTypeChoices.Add(Texts.Get("settings.fileType"), [".json"]);
            if (await picker.PickSaveFileAsync() is { } file)
                Report(() => { _config.Export(file.Path); return true; }, Texts.Get("settings.exported", file.Path), "");
        }
        catch (Exception ex) { Log.Write("UI", ex); }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId) { FileTypeFilter = { ".json" } };
            if (await picker.PickSingleFileAsync() is { } file)
            {
                string? field = null;
                Report(() => _config.Import(file.Path, out field), Texts.Get("settings.imported"), Texts.Get("settings.importInvalid"));
                if (!string.IsNullOrEmpty(field)) BackupResult.Message += " " + Texts.Get("settings.importField", field);
            }
        }
        catch (Exception ex) { Log.Write("UI", ex); }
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
