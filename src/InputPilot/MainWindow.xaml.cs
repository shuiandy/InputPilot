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
        if (App.Current.Config.Problem is { } problem)
        {
            ProblemBar.Message = (problem.Skipped.Count == 0 ? "文件无法读取，已恢复默认设置。"
                : $"这些项无效，已跳过，其他设置照常使用：{string.Join("、", problem.Skipped.Take(5))}{(problem.Skipped.Count > 5 ? $" 等 {problem.Skipped.Count} 项" : "")}。")
                + "原文件保存为 config.json.bad。";
            ProblemBar.IsOpen = true;
        }
        Nav.SelectedItem = Nav.MenuItems[0];
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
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

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args) =>
        Page.Navigate((args.SelectedItemContainer.Tag as string) switch
        {
            "sites" => typeof(SitesPage),
            "terminal" => typeof(TerminalPage),
            "appearance" => typeof(AppearancePage),
            "settings" => typeof(SettingsPage),
            _ => typeof(AppsPage),
        });

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
}
