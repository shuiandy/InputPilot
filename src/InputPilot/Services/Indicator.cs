using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;

namespace InputPilot.Services;

/// <summary>A small badge showing the current state, for a moment or all the time. It never takes focus or mouse input.</summary>
public sealed class Indicator : Win32Window
{
    private const uint ShowMessage = WM_APP + 1, VisibleMs = 900, FollowMs = 150;

    private readonly ConfigStore _config;
    private readonly Lock _gate = new();
    private Badge? _state, _text;     // a text is shown in front of the state until its time is over
    private long _stateUntil, _textUntil;
    private (Badge Badge, AppConfig Config, bool Dark, float Scale)? _drawn;
    private Size _size;
    private Point? _at;

    /// <param name="Message">Shown as it is; null shows what the settings say about the state.</param>
    private sealed record Badge(InputState State, string? Message, nint Window, nint Target);

    // WS_POPUP; layered, click-through, tool window, topmost, no-activate
    public Indicator(ConfigStore config) : base("InputPilot.Indicator", 0x80000000, 0x80000 | 0x20 | 0x80 | 0x8 | 0x08000000)
    {
        _config = config;
        StartThread();
    }

    /// <summary>Null hides it, e.g. in a program where the user does not want to see it.</summary>
    public void Show(EngineStatus? status) => Set(() =>
    {
        _state = status is null ? null : new Badge(status.State, null, status.Context.Window, status.Target);
        _stateUntil = Environment.TickCount64 + VisibleMs;
    });

    /// <summary>A short message in the window in front.</summary>
    public void ShowText(string text) => ShowInFront(InputState.Unknown, text);

    /// <summary>What a state looks like, in the window in front.</summary>
    public void Preview(InputState state) => ShowInFront(state, null);

    private void ShowInFront(InputState state, string? message)
    {
        nint window = Native.GetForegroundWindow();
        Set(() => (_text, _textUntil) = (new Badge(state, message, window, ImeController.FocusTarget(window)), Environment.TickCount64 + VisibleMs));
    }

    private void Set(Action change)
    {
        lock (_gate) change();
        PostMessageW(Handle, ShowMessage, 0, 0);
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg != WM_TIMER && msg != ShowMessage) return null;
        var config = _config.Current;
        long now = Environment.TickCount64;
        Badge? badge;
        bool waiting;
        lock (_gate)
        {
            if (now >= _textUntil) _text = null;
            if (!config.IndicatorAlways && now >= _stateUntil) _state = null;
            badge = _text ?? _state;
            waiting = badge is not null;
        }
        bool lasting = config.IndicatorAlways && badge is not null && ReferenceEquals(badge, _state);
        if (badge is null || config.Indicator == IndicatorPosition.Off || (lasting && !Belongs(badge.Window))) Hide();
        else Draw(badge, config);
        if (waiting) SetTimer(Handle, 1, Native.IdleMilliseconds() < 5000 ? FollowMs : 1000, 0);
        else KillTimer(Handle, 1);
        return 0;
    }

    /// <summary>A lasting badge stays away from other windows, full-screen video and games.</summary>
    private static bool Belongs(nint window) =>
        Native.GetForegroundWindow() == window && GetWindowRect(window, out var r) && Rect(r) != Monitor(window).Screen;

    private void Hide()
    {
        if (_at is null) return;
        ShowWindow(Handle, 0);
        _at = null;
    }

    private void Draw(Badge badge, AppConfig config)
    {
        if (Locate(badge, config.Indicator) is not { } place) { Hide(); return; }
        float dpi = Math.Max(96, GetDpiForWindow(badge.Window)) / 96f;
        float scale = dpi * config.IndicatorSize switch { IndicatorSize.Small => 0.77f, IndicatorSize.Large => 1.4f, _ => 1f };
        bool dark = SystemTheme.Dark;
        bool redraw = _at is null || _drawn is not { } last || last.Badge != badge || last.Config != config || last.Dark != dark || last.Scale != scale;
        string text = redraw ? badge.Message ?? Labels.Badge(badge.State, config) : "";
        using var icon = redraw && config.IndicatorIcon && badge.Message is null ? MethodIcon.Load(badge.State, IconSize(scale)) : null;
        if (redraw) _size = Measure(text, scale, icon is not null);
        var at = Place(place.Anchor, place.Position, _size, dpi,
            place.Position == IndicatorPosition.Mouse ? MonitorAt(place.Anchor.Location).Work : Monitor(badge.Window).Work);
        if (redraw)
        {
            var colors = IndicatorPalette.Of(badge.State, config, dark);
            using var tinted = icon is not null && config.IndicatorIconTinted ? MethodIcon.Tinted(icon, colors.Text) : null;
            using var picture = Render(text, colors, scale, _size, tinted ?? icon);
            Present(picture, at);
            _drawn = (badge, config, dark, scale);
        }
        else if (at != _at) SetWindowPos(Handle, -1, at.X, at.Y, 0, 0, 0x1 | 0x10); // no size, no activate
        _at = at;
    }

    private static (Rectangle Anchor, IndicatorPosition Position)? Locate(Badge badge, IndicatorPosition wanted)
    {
        if (wanted == IndicatorPosition.Mouse && GetCursorPos(out var mouse)) return (new Rectangle(mouse.X, mouse.Y, 1, 1), wanted);
        if (wanted == IndicatorPosition.Caret && CaretLocator.Find(badge.Target) is { } caret) return (caret, wanted);
        if (wanted is IndicatorPosition.ScreenTopRight or IndicatorPosition.ScreenBottomRight) return (Monitor(badge.Window).Work, wanted);
        if (!GetWindowRect(badge.Window, out var r)) return null;
        return (Rect(r), wanted is IndicatorPosition.Caret or IndicatorPosition.Mouse ? IndicatorPosition.BottomCenter : wanted);
    }

    private static Point Place(Rectangle a, IndicatorPosition position, Size size, float dpi, Rectangle work)
    {
        int gap = (int)(6 * dpi), edge = (int)(16 * dpi), middle = a.Left + (a.Width - size.Width) / 2;
        var at = position switch
        {
            IndicatorPosition.Caret => new Point(a.Left + gap, a.Bottom + gap),
            IndicatorPosition.Mouse => new Point(a.Left + edge, a.Top + edge),
            IndicatorPosition.WindowTop => new Point(middle, a.Top + (int)(56 * dpi)),
            IndicatorPosition.WindowCenter => new Point(middle, a.Top + (a.Height - size.Height) / 2),
            IndicatorPosition.ScreenTopRight => new Point(a.Right - size.Width - edge, a.Top + edge),
            IndicatorPosition.ScreenBottomRight => new Point(a.Right - size.Width - edge, a.Bottom - size.Height - edge),
            _ => new Point(middle, a.Bottom - size.Height - (int)(64 * dpi)),
        };
        return new Point(Math.Clamp(at.X, work.Left, Math.Max(work.Left, work.Right - size.Width)),
            Math.Clamp(at.Y, work.Top, Math.Max(work.Top, work.Bottom - size.Height)));
    }

    private static Font FontFor(string text, float scale) =>
        new("Microsoft YaHei UI", (text.Length == 2 && text.All(char.IsAscii) ? 10.5f : 14f) * scale, FontStyle.Bold, GraphicsUnit.Pixel);

    private static int IconSize(float scale) => (int)Math.Round(18 * scale);

    /// <summary>What the icon and the space around it add on the left of the text.</summary>
    private static int IconRoom(float scale) => IconSize(scale) + (int)(9 * scale);

    private static Size Measure(string text, float scale, bool icon)
    {
        int height = (int)(26 * scale);
        if (!icon && text.Length <= 2 && (text.Length == 1 || text.All(char.IsAscii))) return new Size(height, height);
        using var font = FontFor(text, scale);
        using var g = Graphics.FromHwnd(0);
        return new Size((int)Math.Ceiling(g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width) + (icon ? IconRoom(scale) + (int)(8 * scale) : (int)(20 * scale)), height);
    }

    private static Bitmap Render(string text, BadgeColors colors, float scale, Size size, Bitmap? icon)
    {
        int width = size.Width, height = size.Height;
        using var font = FontFor(text, scale);
        var bitmap = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float corner = 12 * scale, bottom = height - 1, right = width - 1;
        using var path = new GraphicsPath();
        path.AddArc(0, 0, corner, corner, 180, 90);
        path.AddArc(right - corner, 0, corner, corner, 270, 90);
        path.AddArc(right - corner, bottom - corner, corner, corner, 0, 90);
        path.AddArc(0, bottom - corner, corner, corner, 90, 90);
        path.CloseFigure();
        using var fill = new SolidBrush(colors.Back);
        g.FillPath(fill, path);
        if (colors.Border is { } border)
        {
            using var line = new Pen(border);
            g.DrawPath(line, path);
        }
        using var center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        center.FormatFlags |= StringFormatFlags.NoWrap;
        using var ink = new SolidBrush(colors.Text);
        int left = 0, end = 0;
        if (icon is not null)
        {
            left = IconRoom(scale);
            end = (int)(8 * scale);
            g.DrawImage(icon, new Rectangle((int)(5 * scale), (height - icon.Height) / 2, icon.Width, icon.Height));
        }
        g.DrawString(text, font, ink, new RectangleF(left, 0, width - left - end, height + scale), center);
        return bitmap;
    }

    private void Present(Bitmap bitmap, Point position)
    {
        var at = new Native.POINT { X = position.X, Y = position.Y };
        var extent = new Native.POINT { X = bitmap.Width, Y = bitmap.Height };
        var origin = default(Native.POINT);
        uint blend = 0x01FF0000; // AC_SRC_OVER, full opacity, per-pixel alpha
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), handle = bitmap.GetHbitmap(Color.FromArgb(0));
        nint previous = SelectObject(memory, handle);
        try
        {
            UpdateLayeredWindow(Handle, screen, in at, in extent, memory, in origin, 0, in blend, 2);
            SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x40); // topmost, no size/move/activate, show
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(handle);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    private static Rectangle Rect(Native.RECT r) => Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);

    private static (Rectangle Screen, Rectangle Work) Monitor(nint window)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(MonitorFromWindow(window, 2), ref info);
        return (Rect(info.rcMonitor), Rect(info.rcWork));
    }

    private static (Rectangle Screen, Rectangle Work) MonitorAt(Point point)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(MonitorFromPoint(new Native.POINT { X = point.X, Y = point.Y }, 2), ref info);
        return (Rect(info.rcMonitor), Rect(info.rcWork));
    }

    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public Native.RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Native.POINT pt, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Native.POINT point);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Native.RECT rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint handle);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint screen, in Native.POINT at, in Native.POINT size, nint source, in Native.POINT origin, uint key, in uint blend, uint flags);
}
