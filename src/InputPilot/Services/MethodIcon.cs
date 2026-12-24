using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using InputPilot.Core.Config;
using InputPilot.Core.Ime;
using Microsoft.Win32;

namespace InputPilot.Services;

/// <summary>The icon an input method has registered with Windows.</summary>
public static class MethodIcon
{
    /// <summary>Null for a plain keyboard, and for an input method without an icon that can be read.</summary>
    public static Bitmap? Load(InputState state, int size)
    {
        if (Labels.MethodOf(state) is not { } id) return null;
        string key = $@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\CTF\TIP\{id.Clsid:B}\LanguageProfile\0x{id.Language:X8}\{id.Profile:B}";
        if (Registry.GetValue(key, "IconFile", null) is not string { Length: > 0 } file) return null;
        // A negative index is a resource number; the function below understands both.
        int index = Registry.GetValue(key, "IconIndex", 0) is int i ? i : 0;
        var icons = new nint[1];
        if (PrivateExtractIconsW(Environment.ExpandEnvironmentVariables(file), index, size, size, icons, new uint[1], 1, 0) is 0 or uint.MaxValue || icons[0] == 0) return null;
        try
        {
            using var icon = Icon.FromHandle(icons[0]);
            return icon.ToBitmap();
        }
        finally { DestroyIcon(icons[0]); }
    }

    /// <summary>A copy in one color.</summary>
    public static Bitmap Tinted(Bitmap icon, Color color)
    {
        var area = new Rectangle(0, 0, icon.Width, icon.Height);
        var pixels = new int[area.Width * area.Height];
        var data = icon.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb); // four bytes a pixel, so rows have no padding
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        icon.UnlockBits(data);
        IconTint.Apply(pixels, color);
        var result = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
        data = result.LockBits(area, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        result.UnlockBits(data);
        return result;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, [Out] nint[] icons, [Out] uint[] ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
