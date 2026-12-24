using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Input;
using InputPilot.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace InputPilot;

public partial class App : Application
{
    private static Mutex? _instance;
    private EventWaitHandle? _showRequest;
    private DispatcherQueue _ui = null!;
    private SwitchEngine? _engine;
    private Indicator? _indicator;
    private TrayIcon? _tray;
    private MainWindow? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => Log.Write("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Fatal", e.ExceptionObject as Exception);
    }

    public static new App Current => (App)Application.Current;
    public ConfigStore Config { get; private set; } = null!;
    public HotkeyListener Hotkeys { get; private set; } = null!;

    /// <summary>The last program the user typed in; this app's own window never counts.</summary>
    public EngineStatus? Status { get; private set; }

    /// <summary>Raised on the UI thread.</summary>
    public event Action? StatusChanged;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // A test instance with its own data folder may run next to the real one.
        string scope = Environment.GetEnvironmentVariable("INPUTPILOT_DATA") is { Length: > 0 } ? ".Test" : "";
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "InputPilot.Show" + scope);
        _instance = new Mutex(true, "InputPilot.Instance" + scope, out bool first);
        if (!first)
        {
            _showRequest.Set();
            Environment.Exit(0);
        }

        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        _ui = DispatcherQueue.GetForCurrentThread();
        Config = new ConfigStore(ConfigStore.DefaultDirectory);
        new Thread(() => { while (_showRequest.WaitOne()) _ui.TryEnqueue(ShowWindow); }) { IsBackground = true }.Start();

        _indicator = new Indicator();
        _tray = new TrayIcon
        {
            Open = () => _ui.TryEnqueue(ShowWindow),
            Exit = () => _ui.TryEnqueue(Quit),
            Config = Config,
            Program = () => Status?.Context,
        };
        _tray.Start();

        _engine = new SwitchEngine(Config);
        _engine.Failed += e => Log.Write("Engine", e);
        _engine.StatusChanged += OnStatus;
        _engine.Start();
        Hotkeys = new HotkeyListener(Config, e => Log.Write("Hotkeys", e));
        Hotkeys.Pressed += OnShortcut;

        if (!Environment.GetCommandLineArgs().Contains("--minimized")) ShowWindow();
    }

    private void OnShortcut(ShortcutAction action)
    {
        if (action == ShortcutAction.ToggleEnabled)
        {
            Config.Update(c => c with { Enabled = !c.Enabled });
            if (Config.Current.Indicator != IndicatorPosition.Off) _indicator?.ShowText(Config.Current.Enabled ? "自动切换已开启" : "自动切换已暂停");
            return;
        }
        _engine?.Request(action switch
        {
            ShortcutAction.Chinese => InputState.Chinese,
            ShortcutAction.English => InputState.English,
            _ => InputState.EnglishKeyboard,
        });
    }

    private void OnStatus(EngineStatus status)
    {
        if (status.Announce && status.State != InputState.Unknown && Config.Current.Indicator != IndicatorPosition.Off)
            _indicator?.Show(status, Config.Current.Indicator);
        _ui.TryEnqueue(() => { Status = status; StatusChanged?.Invoke(); });
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow();
            _window.Closed += (_, _) => _window = null; // closing frees the UI; the tray keeps running
        }
        _window.BringToFront();
    }

    private void Quit()
    {
        Hotkeys.Dispose();
        _engine?.Dispose();
        _tray?.Dispose();
        _indicator?.Dispose();
        Exit();
    }
}
