using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using InputPilot.Core.Config;
using InputPilot.Core.Engine;
using InputPilot.Core.Ime;
using InputPilot.Core.Interop;

namespace InputPilot.Services;

/// <summary>A small badge near the caret showing the current state. It never takes focus or mouse input.</summary>
public sealed class Indicator : Win32Window
{
    private const uint ShowMessage = WM_APP + 1, VisibleMs = 900;
    private volatile Request? _request;
    private long _textUntil;
    private sealed record Request(string Text, Color Color, Rectangle Anchor, bool AtCaret, int Dpi);

    // WS_POPUP; layered, click-through, tool window, topmost, no-activate
    public Indicator() : base("InputPilot.Indicator", 0x80000000, 0x80000 | 0x20 | 0x80 | 0x8 | 0x08000000) => StartThread();

    public void Show(EngineStatus status, IndicatorPosition position)
    {
        if (Environment.TickCount64 < Volatile.Read(ref _textUntil)) return;
        Rectangle? caret = position == IndicatorPosition.Caret ? CaretLocator.Find(status.Target) : null;
        Native.RECT bounds = default;
        if (caret is null && !GetWindowRect(status.Context.Window, out bounds)) return;
        var anchor = caret ?? Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        var (text, color) = status.State switch
        {
            InputState.Chinese => ("中", Color.FromArgb(0xD8, 0x3B, 0x3B)),
            InputState.English => ("英", Color.FromArgb(0x2B, 0x6C, 0xD4)),
            _ => ("EN", Color.FromArgb(0x4A, 0x4F, 0x57)),
        };
        _request = new Request(text, color, anchor, caret is not null, (int)Math.Max(96, GetDpiForWindow(status.Context.Window)));
        PostMessageW(Handle, ShowMessage, 0, 0);
    }

    /// <summary>A short sentence at the bottom of the window in front. State badges wait until it is gone.</summary>
    public void ShowText(string text)
    {
        nint window = Native.GetForegroundWindow();
        if (!GetWindowRect(window, out var bounds)) return;
        Volatile.Write(ref _textUntil, Environment.TickCount64 + VisibleMs);
        _request = new Request(text, Color.FromArgb(0x4A, 0x4F, 0x57), Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
            false, (int)Math.Max(96, GetDpiForWindow(window)));
        PostMessageW(Handle, ShowMessage, 0, 0);
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == WM_TIMER) { KillTimer(Handle, 1); ShowWindow(Handle, 0); return 0; }
        if (msg != ShowMessage) return null;
        if (_request is { } request) { Draw(request); SetTimer(Handle, 1, VisibleMs, 0); }
        return 0;
    }

    private void Draw(Request request)
    {
        float scale = request.Dpi / 96f;
        int size = (int)(26 * scale), gap = (int)(6 * scale);
        using var font = new Font("Microsoft YaHei UI", (request.Text.Length == 2 ? 10.5f : 14f) * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        int width = request.Text.Length <= 2 ? size : Measure(request.Text, font) + (int)(20 * scale);
        using var bitmap = new Bitmap(width, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float corner = 12 * scale, edge = size - 1, right = width - 1;
            using var path = new GraphicsPath();
            path.AddArc(0, 0, corner, corner, 180, 90);
            path.AddArc(right - corner, 0, corner, corner, 270, 90);
            path.AddArc(right - corner, edge - corner, corner, corner, 0, 90);
            path.AddArc(0, edge - corner, corner, corner, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(request.Color);
            g.FillPath(fill, path);
            using var center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(request.Text, font, Brushes.White, new RectangleF(0, 0, width, size + scale), center);
        }

        var a = request.Anchor;
        var at = request.AtCaret
            ? new Native.POINT { X = a.Left + gap, Y = a.Bottom + gap }
            : new Native.POINT { X = a.Left + (a.Width - width) / 2, Y = a.Bottom - size - (int)(64 * scale) };
        var extent = new Native.POINT { X = width, Y = size };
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

    private static int Measure(string text, Font font)
    {
        using var g = Graphics.FromHwnd(0);
        return (int)Math.Ceiling(g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width);
    }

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
