using System.ComponentModel;
using System.Diagnostics;
using InputPilot.Core.Admin;
using InputPilot.Core.Config;
using InputPilot.Core.Interop;
using InputPilot.Core.Update;
using Microsoft.Win32;

namespace InputPilot.Services;

/// <summary>The installing side. The new version runs from where it was unpacked, waits for the old one to exit,
/// takes its place and starts. When it does not start properly, the old version is put back.
/// Turning on administrator mode is an installation into the protected folder, and turning it off one back into the user's.</summary>
public static class UpdateInstall
{
    public const string Minimized = "--minimized";
    private const string Argument = "--install", From = "--from", Admin = "--admin";
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(30), FileWait = TimeSpan.FromSeconds(15), StartWait = TimeSpan.FromSeconds(60);
    public static readonly bool Test = Environment.GetEnvironmentVariable("INPUTPILOT_DATA") is { Length: > 0 };

    /// <summary>A test instance with its own data folder may run next to the real one, and installs into that folder.</summary>
    public static string Scope => Test ? ".Test" : "";
    private static string Data => ConfigStore.DefaultDirectory;
    // The elevated program must not run or install anything from a folder that other programs can write to.
    public static string Staging => AdminMode.Active ? AdminMode.Staging : Path.Combine(Data, "update");
    private static string FailedFile => AdminMode.Active ? AdminMode.FailedFile : Path.Combine(Data, "update-failed.txt");
    private static string Target => AdminMode.Active ? AdminMode.Folder : UserFolder;
    internal static string UserExe => Path.Combine(UserFolder, Installer.ExeName);
    private static string UserFolder => Test ? Path.Combine(Data, "installed")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "InputPilot");

    public static Version? FailedVersion
    {
        get
        {
            try { return Version.TryParse(File.ReadAllText(FailedFile), out var version) ? version : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Also works by hand after unpacking a release: InputPilot.exe --install</summary>
    public static bool RunIfRequested(string[] args)
    {
        if (!args.Contains(Argument)) return false;
        int from = Array.IndexOf(args, From);
        string? previous = from >= 0 && from + 1 < args.Length ? args[from + 1] : null;
        string[] options = args.Contains(Minimized) ? [Minimized] : [];
        bool admin = args.Contains(Admin);
        if (admin && Elevation.Current != ElevationType.Full) return true; // only through the UAC prompt of a user who is an administrator
        string failed = admin ? AdminMode.FailedFile : FailedFile;
        try
        {
            UserFiles.Run(() => Directory.CreateDirectory(Data)); // not there yet on a PC where InputPilot never ran
            Install(options, admin);
            File.Delete(failed);
        }
        catch (Exception e)
        {
            Log.Write("Install", e);
            try { File.WriteAllText(failed, Updater.Short(typeof(App).Assembly.GetName().Version!).ToString()); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            if (admin && !AdminMode.Enabled && AdminMode.Unregister()) AdminSwitch.RemoveFolder();
            if (previous is null || !File.Exists(previous) || Signals.Running()) return true;
            if (!admin) Start(previous, options);
            else if (AdminMode.Enabled) AdminMode.Start();
            else AdminSwitch.StartAsUser(previous);
        }
        return true;
    }

    private static void Install(string[] options, bool admin)
    {
        bool wasAdmin = AdminMode.Enabled;
        var installer = new Installer(admin ? AdminMode.Folder : UserFolder);
        installer.Prepare(AppContext.BaseDirectory);
        for (long until = Environment.TickCount64 + (long)ExitWait.TotalMilliseconds; Signals.Running(); Thread.Sleep(100))
            if (Environment.TickCount64 > until) throw new TimeoutException("InputPilot is still running.");
        installer.Swap(FileWait);

        using var started = new EventWaitHandle(false, EventResetMode.ManualReset, Signals.Started);
        Process? program = null;
        try
        {
            if (admin)
            {
                AdminMode.Register();
                AdminMode.Start();
            }
            else program = Start(installer.Exe, options);
            for (long until = Environment.TickCount64 + (long)StartWait.TotalMilliseconds; !started.WaitOne(200);)
            {
                if (program?.HasExited == true) throw new InvalidOperationException($"The new version exited with code {program.ExitCode}.");
                if (Environment.TickCount64 > until) throw new TimeoutException("The new version did not finish starting.");
            }
            if (admin && options.Length == 0) Signals.Set(Signals.Show); // the task always starts it minimized
        }
        catch
        {
            if (program is { HasExited: false }) { program.Kill(); program.WaitForExit(5000); }
            if (admin)
            {
                foreach (var running in Process.GetProcessesByName("InputPilot"))
                    using (running)
                        if (string.Equals(Native.ProcessPath((uint)running.Id), installer.Exe, StringComparison.OrdinalIgnoreCase)) { running.Kill(); running.WaitForExit(5000); }
                if (!wasAdmin) AdminMode.Unregister();
            }
            installer.Restore(FileWait);
            throw;
        }
        finally { program?.Dispose(); }
    }

    /// <summary>Tells a waiting installer that this version works.</summary>
    public static void ReportStarted()
    {
        Signals.Set(Signals.Started);
        if (Test || !string.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Target, StringComparison.OrdinalIgnoreCase)) return;
        Startup.FollowMove();
        // Written by setup.iss. After an update Windows would otherwise go on showing the version that was set up.
        using var entry = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\InputPilot_is1", writable: true);
        entry?.SetValue("DisplayVersion", Updater.Short(typeof(App).Assembly.GetName().Version!).ToString());
    }

    public static void Launch(bool minimized)
    {
        string[] options = minimized ? [Minimized] : [];
        Start(Path.Combine(UpdateClient.AppFolder(Staging), Installer.ExeName), [Argument, .. AdminMode.Active ? [Admin] : Array.Empty<string>(), From, Environment.ProcessPath!, .. options]).Dispose();
    }

    /// <summary>Asks for administrator rights and installs this copy into the protected folder. False when the user says no.</summary>
    public static bool LaunchElevated(bool minimized)
    {
        string[] options = minimized ? [Minimized] : [];
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [Argument, Admin, From, Environment.ProcessPath!, .. options])
                { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory })?.Dispose();
            return true;
        }
        catch (Win32Exception e)
        {
            if (e.NativeErrorCode != 1223) Log.Write("Admin", e); // 1223: declined
            return false;
        }
    }

    /// <summary>Puts this copy, from the protected folder, back into the user's folder and starts it there.</summary>
    public static void ReturnToUser() => RunIfRequested([Argument, From, Path.Combine(UserFolder, Installer.ExeName)]);

    public static void CleanUp()
    {
        try
        {
            new Installer(Target).CleanUp();
            if (Directory.Exists(Staging)) Directory.Delete(Staging, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Update", e); }
    }

    // A program keeps its working folder open, so it must not be one that gets replaced.
    private static Process Start(string exe, string[] args) =>
        Process.Start(new ProcessStartInfo(exe, args) { WorkingDirectory = Elevation.Current == ElevationType.Full ? Environment.SystemDirectory : Data }) ?? throw new IOException("The program did not start.");
}
