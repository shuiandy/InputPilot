using System.Diagnostics;
using InputPilot.Core.Config;
using InputPilot.Core.Update;
using Microsoft.Win32;

namespace InputPilot.Services;

/// <summary>The installing side. The new version runs from where it was unpacked, waits for the old one to exit,
/// takes its place and starts. When it does not start properly, the old version is put back.</summary>
public static class UpdateInstall
{
    private const string Argument = "--install", From = "--from", Minimized = "--minimized";
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(30), FileWait = TimeSpan.FromSeconds(15), StartWait = TimeSpan.FromSeconds(60);
    private static readonly bool Test = Environment.GetEnvironmentVariable("INPUTPILOT_DATA") is { Length: > 0 };

    /// <summary>A test instance with its own data folder may run next to the real one, and installs into that folder.</summary>
    public static string Scope => Test ? ".Test" : "";
    public static string InstanceName => "InputPilot.Instance" + Scope;
    private static string StartedName => "InputPilot.Started" + Scope;
    private static string Data => ConfigStore.DefaultDirectory;
    public static string Staging => Path.Combine(Data, "update");
    private static string FailedFile => Path.Combine(Data, "update-failed.txt");
    private static string Target => Test ? Path.Combine(Data, "installed")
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
        try
        {
            Directory.CreateDirectory(Data); // not there yet on a PC where InputPilot never ran
            Install(options);
            File.Delete(FailedFile);
        }
        catch (Exception e)
        {
            Log.Write("Install", e);
            try { File.WriteAllText(FailedFile, Updater.Short(typeof(App).Assembly.GetName().Version!).ToString()); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            if (previous is not null && File.Exists(previous) && !Running()) Start(previous, options);
        }
        return true;
    }

    private static void Install(string[] options)
    {
        var installer = new Installer(Target);
        installer.Prepare(AppContext.BaseDirectory);
        for (long until = Environment.TickCount64 + (long)ExitWait.TotalMilliseconds; Running(); Thread.Sleep(100))
            if (Environment.TickCount64 > until) throw new TimeoutException("InputPilot is still running.");
        installer.Swap(FileWait);

        using var started = new EventWaitHandle(false, EventResetMode.ManualReset, StartedName);
        Process? program = null;
        try
        {
            program = Start(installer.Exe, options);
            for (long until = Environment.TickCount64 + (long)StartWait.TotalMilliseconds; !started.WaitOne(200);)
            {
                if (program.HasExited) throw new InvalidOperationException($"The new version exited with code {program.ExitCode}.");
                if (Environment.TickCount64 > until) throw new TimeoutException("The new version did not finish starting.");
            }
        }
        catch
        {
            if (program is { HasExited: false }) { program.Kill(); program.WaitForExit(5000); }
            installer.Restore(FileWait);
            throw;
        }
        finally { program?.Dispose(); }
    }

    /// <summary>Tells a waiting installer that this version works.</summary>
    public static void ReportStarted()
    {
        if (EventWaitHandle.TryOpenExisting(StartedName, out var started)) using (started) started.Set();
        if (Test || !string.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Target, StringComparison.OrdinalIgnoreCase)) return;
        Startup.FollowMove();
        // Written by setup.iss. After an update Windows would otherwise go on showing the version that was set up.
        using var entry = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\InputPilot_is1", writable: true);
        entry?.SetValue("DisplayVersion", Updater.Short(typeof(App).Assembly.GetName().Version!).ToString());
    }

    public static void Launch(bool minimized)
    {
        string[] options = minimized ? [Minimized] : [];
        Start(Path.Combine(UpdateClient.AppFolder(Staging), Installer.ExeName), [Argument, From, Environment.ProcessPath!, .. options]).Dispose();
    }

    public static void CleanUp()
    {
        try
        {
            new Installer(Target).CleanUp();
            if (Directory.Exists(Staging)) Directory.Delete(Staging, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Update", e); }
    }

    private static bool Running()
    {
        if (!Mutex.TryOpenExisting(InstanceName, out var instance)) return false;
        instance.Dispose();
        return true;
    }

    // A program keeps its working folder open, so it must not be one that gets replaced.
    private static Process Start(string exe, string[] args) =>
        Process.Start(new ProcessStartInfo(exe, args) { WorkingDirectory = Data }) ?? throw new IOException("The program did not start.");
}
