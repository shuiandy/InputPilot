using System.Security.Principal;
using InputPilot.Core.Update;

namespace InputPilot.Core.Admin;

/// <summary>
/// Administrator mode: a copy of the program in Program Files runs elevated, because Windows keeps other programs away from
/// elevated windows. Everything it loads or installs from lies in that folder, which only administrators can change.
/// The copy in the user's folder stays and only hands over to it.
/// </summary>
public static class AdminMode
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "InputPilot");
    private static readonly string User = ReadUser();

    public static string Folder => Path.Combine(Root, "app");
    public static string Exe => Path.Combine(Folder, Installer.ExeName);
    public static string Staging => Path.Combine(Root, "update");
    public static string FailedFile => Path.Combine(Root, "update-failed.txt");
    private static string Users => Path.Combine(Root, "users");
    private static string Marker => Path.Combine(Users, User); // several users of a PC can turn it on

    public static bool Enabled => File.Exists(Marker) && File.Exists(Exe);

    /// <summary>This process runs from the protected folder, whether elevated or not.</summary>
    public static bool InFolder { get; } = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).Equals(Folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>This process is the elevated program.</summary>
    public static bool Active { get; } = InFolder && Elevation.Current == ElevationType.Full;

    public static void Register()
    {
        AdminTask.Register(Exe, User);
        Directory.CreateDirectory(Users);
        File.WriteAllText(Marker, "");
    }

    /// <summary>True when no other user needs the program folder any more.</summary>
    public static bool Unregister()
    {
        AdminTask.Delete(User);
        if (!Directory.Exists(Users)) return true;
        File.Delete(Marker);
        return !Directory.EnumerateFiles(Users).Any();
    }

    public static void Start() => AdminTask.Start(User);

    /// <summary>Arguments for cmd.exe that remove the folder once nothing in it runs any more.</summary>
    public static string RemoveCommand => RemovalOf(Root, Environment.SystemDirectory);

    // The folder cannot be renamed while a program in it runs, so nobody ever sees half of it.
    internal static string RemovalOf(string folder, string system) =>
        $"/d /c \"rmdir /s /q \"{folder}.old\" & for /l %i in (1,1,180) do @(move \"{folder}\" \"{folder}.old\" && rmdir /s /q \"{folder}.old\" && exit) & \"{system}\\ping.exe\" -n 2 127.0.0.1\"";

    private static string ReadUser()
    {
        if (!OperatingSystem.IsWindows()) return "";
        using var me = WindowsIdentity.GetCurrent();
        return me.User!.Value;
    }
}
