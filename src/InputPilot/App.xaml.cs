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
    public Updater Updates { get; private set; } = null!;

    /// <summary>The last program the user typed in; this app's own window never counts.</summary>
    public EngineStatus? Status { get; private set; }

    /// <summary>Raised on the UI thread.</summary>
    public event Action? StatusChanged;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "InputPilot.Show" + UpdateInstall.Scope);
        _instance = new Mutex(true, UpdateInstall.InstanceName, out bool first);
        if (!first)
        {
            _showRequest.Set();
            Environment.Exit(0);
        }

        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        _ui = DispatcherQueue.GetForCurrentThread();
        Config = new ConfigStore(ConfigStore.DefaultDirectory);
        new Thread(() => { while (_showRequest.WaitOne()) _ui.TryEnqueue(ShowWindow); }) { IsBackground = true }.Start();

        _indicator = new Indicator(Config);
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
        _engine.CapsLockChanged += OnCapsLock;
        _engine.Start();
        Hotkeys = new HotkeyListener(Config, e => Log.Write("Hotkeys", e));
        Hotkeys.Pressed += OnShortcut;

        Updates = new Updater(Config, () => _ui.TryEnqueue(() => { if (_window is null) InstallUpdate(minimized: true); }));
        // The window says what is wrong with the settings, so open it even when starting with Windows.
        if (Config.Problem is not null || !Environment.GetCommandLineArgs().Contains("--minimized")) ShowWindow();
        UpdateInstall.ReportStarted();
    }

    private void OnShortcut(ShortcutAction action, long since, InputTarget target)
    {
        if (_engine?.Run(action, since, target) != false) return;
        Config.Update(c => c with { Enabled = !c.Enabled });
        _indicator?.ShowText(Config.Current.Enabled ? "自动切换已开启" : "自动切换已暂停");
    }

    private void OnCapsLock(bool on)
    {
        if (Config.Current.ShowCapsLock && !HiddenIn(Status)) _indicator?.ShowText(on ? "大写锁定已开启" : "大写锁定已关闭");
    }

    private bool HiddenIn(EngineStatus? status) => status is not null && Config.Current.App(status.Context.Process)?.HideIndicator == true;

    /// <summary>Shows what the badge looks like while the user changes its settings.</summary>
    public void PreviewIndicator(InputState state) => _indicator?.Preview(state);

    private void OnStatus(EngineStatus status)
    {
        if (status.State == InputState.Unknown || HiddenIn(status)) _indicator?.Show(null);
        else if (status.Announce) _indicator?.Show(status);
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

    /// <summary>Hands over to the downloaded version, which replaces this one and starts again.</summary>
    public void InstallUpdate(bool minimized)
    {
        if (Updates.Launch(minimized)) Quit();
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
