using Microsoft.Win32;

namespace InputPilot.Services;

public static class SystemTheme
{
    private static long _until;
    private static bool _dark;

    /// <summary>Whether Windows shows apps in dark mode. A change is noticed within two seconds.</summary>
    public static bool Dark
    {
        get
        {
            if (Environment.TickCount64 < Volatile.Read(ref _until)) return Volatile.Read(ref _dark);
            bool dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
            Volatile.Write(ref _dark, dark);
            Volatile.Write(ref _until, Environment.TickCount64 + 2000);
            return dark;
        }
    }
}
