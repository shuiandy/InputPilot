using System.Drawing;
using System.Runtime.InteropServices;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, [Out] nint[] icons, [Out] uint[] ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
