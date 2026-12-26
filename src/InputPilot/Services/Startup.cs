using InputPilot.Core.Admin;
using Microsoft.Win32;

namespace InputPilot.Services;

public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "InputPilot";
    private static string Command => !UpdateInstall.Test && AdminMode.InFolder && File.Exists(UpdateInstall.UserExe)
        ? $"\"{UpdateInstall.UserExe}\" --minimized"
        : $"\"{Environment.ProcessPath}\" --minimized";

    /// <summary>After the program moved to the installed folder, starts that copy at logon instead of the old one.</summary>
    public static void FollowMove()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(Name) is string && !Enabled) Enabled = true;
    }

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }
}
