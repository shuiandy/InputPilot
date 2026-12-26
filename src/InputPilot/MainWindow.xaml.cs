using InputPilot.Core.Languages;
using InputPilot.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.UI;

namespace InputPilot;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        var root = (FrameworkElement)Content;
        root.ActualThemeChanged += (_, _) => ColorCaptionButtons(root.ActualTheme);
        root.Loaded += (_, _) => ColorCaptionButtons(root.ActualTheme);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "inputpilot.ico"));
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        double scale = GetDpiForWindow(hwnd) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        int width = Math.Min((int)(860 * scale), area.Width), height = Math.Min((int)(640 * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        ShowLabels();
        ProblemBar.IsOpen = App.Current.Config.Problem is not null;
        App.Current.Config.Changed += OnConfig;
        Closed += (_, _) => App.Current.Config.Changed -= OnConfig;
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    private void OnConfig() => DispatcherQueue.TryEnqueue(() => ProblemBar.IsOpen = App.Current.Config.Problem is not null);

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
    }

    /// <summary>Shows everything in the current language, staying on the same page.</summary>
    public void ShowLanguage()
    {
        ShowLabels();
        OpenPage();
    }

    private void ShowLabels()
    {
        foreach (NavigationViewItem item in Nav.MenuItems)
            item.Content = item.Tag switch
            {
                "sites" => Texts.Get("sites.title"),
                "terminal" => Texts.Get("terminal.title"),
                "appearance" => Texts.Get("appearance.title"),
                "settings" => Texts.Get("settings.title"),
                _ => Texts.Get("apps.title"),
            };
        if (App.Current.Config.Problem is not { } problem) return;
        string skipped = Texts.List(problem.Skipped.Take(5));
        ProblemBar.Title = Texts.Get("problem.title");
        ProblemBar.Message = problem.Skipped.Count switch
        {
            0 => Texts.Get("problem.unreadable"),
            <= 5 => Texts.Get("problem.skipped", skipped),
            _ => Texts.Get("problem.skippedMany", skipped, problem.Skipped.Count),
        };
    }

    /// <summary>With content in the title bar, Windows does not recolor the caption buttons for dark mode.</summary>
    private void ColorCaptionButtons(ElementTheme theme)
    {
        byte tone = theme == ElementTheme.Dark ? (byte)255 : (byte)0;
        var bar = AppWindow.TitleBar;
        bar.ButtonForegroundColor = bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = Color.FromArgb(255, tone, tone, tone);
        bar.ButtonInactiveForegroundColor = Color.FromArgb(255, 128, 128, 128);
        bar.ButtonHoverBackgroundColor = Color.FromArgb(24, tone, tone, tone);
        bar.ButtonPressedBackgroundColor = Color.FromArgb(16, tone, tone, tone);
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args) => OpenPage();

    private void OpenPage()
    {
        Page.Navigate((Nav.SelectedItem as NavigationViewItem)?.Tag switch
        {
            "sites" => typeof(SitesPage),
            "terminal" => typeof(TerminalPage),
            "appearance" => typeof(AppearancePage),
            "settings" => typeof(SettingsPage),
            _ => typeof(AppsPage),
        });
        Page.BackStack.Clear();
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
}
