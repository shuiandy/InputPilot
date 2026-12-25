using System.Diagnostics;
using System.Runtime.InteropServices;
using InputPilot.Core.Admin;

namespace InputPilot.Services;

/// <summary>Moves between the normal program and the elevated one in the protected folder (see <see cref="AdminMode"/>).
/// Turning it on is <see cref="UpdateInstall.LaunchElevated"/>.</summary>
public static class AdminSwitch
{
    private const string Remove = "--remove-admin"; // used by setup.iss
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(15);

    public static bool Available => !UpdateInstall.Test && (AdminMode.Active || Elevation.Current == ElevationType.Limited);

    /// <summary>Uninstalling: removes the elevated copy.</summary>
    public static bool RunIfRequested(string[] args)
    {
        if (!args.Contains(Remove)) return false;
        try { if (AdminMode.Unregister()) RemoveFolder(); }
        catch (Exception e) { Log.Write("Admin", e); Environment.ExitCode = 1; }
        return true;
    }

    /// <summary>A normal start while administrator mode is on: lets the elevated copy run instead. True means this process is done.</summary>
    public static bool HandOver(string[] args)
    {
        if (UpdateInstall.Test || AdminMode.Active) return false;
        if (!AdminMode.Enabled)
        {
            if (!AdminMode.InFolder) return false;
            Signals.Set(Signals.TakenBack); // it was just turned off, see TurnOff
            UpdateInstall.ReturnToUser();
            return true;
        }
        bool minimized = args.Contains(UpdateInstall.Minimized);
        try
        {
            if (!Signals.Running())
            {
                // Someone ran a newer setup. At logon a prompt out of nowhere would be odd, the old version does until then.
                if (!minimized && !AdminMode.InFolder && VersionOf(Environment.ProcessPath!) > VersionOf(AdminMode.Exe) && UpdateInstall.LaunchElevated(false)) return true;
                AdminMode.Start();
            }
            for (long until = Environment.TickCount64 + (long)StartWait.TotalMilliseconds; Environment.TickCount64 < until; Thread.Sleep(100))
                if (minimized ? Signals.Running() : Signals.Set(Signals.Show)) return true;
            throw new TimeoutException("The elevated program did not start.");
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            Log.Write("Admin", e);
            return false; // without administrator rights is better than not at all
        }
    }

    /// <summary>Called in the elevated program. True means the normal one is taking over and this one should exit.</summary>
    public static bool TurnOff()
    {
        try
        {
            using var taken = Signals.Create(Signals.TakenBack);
            bool last = AdminMode.Unregister();
            // The copy in the user's folder may be older by now, so this version first puts itself there.
            StartAsUser(AdminMode.Exe);
            if (!taken.WaitOne(StartWait))
            {
                AdminMode.Register();
                throw new TimeoutException("The normal program did not start.");
            }
            if (last) RemoveFolder();
            return true;
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            Log.Write("Admin", e);
            return false;
        }
    }

    /// <summary>Starts a program without administrator rights: the running Explorer does it, and that is not elevated.</summary>
    public static void StartAsUser(string exe) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), [exe]) { WorkingDirectory = Environment.SystemDirectory })?.Dispose();

    public static void RemoveFolder() =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), AdminMode.RemoveCommand) { WorkingDirectory = Environment.SystemDirectory, CreateNoWindow = true })?.Dispose();

    private static Version VersionOf(string exe) => Version.TryParse(FileVersionInfo.GetVersionInfo(exe).FileVersion, out var version) ? version : new();
}
