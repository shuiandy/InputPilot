using System.Security.AccessControl;
using System.Security.Principal;

namespace InputPilot.Services;

/// <summary>Named events and the mutex by which the running program, a second start, the installers and setup.iss find each other.</summary>
public static class Signals
{
    public static string Show => "InputPilot.Show" + UpdateInstall.Scope;
    public static string Exit => "InputPilot.Exit" + UpdateInstall.Scope;
    public static string Started => "InputPilot.Started" + UpdateInstall.Scope;
    public static string TakenBack => "InputPilot.TakenBack" + UpdateInstall.Scope;
    private static string Instance => "InputPilot.Instance" + UpdateInstall.Scope;

    /// <summary>What an elevated program creates is closed to the user's other programs by default, so the user is named here.</summary>
    public static EventWaitHandle Create(string name)
    {
        var access = new EventWaitHandleSecurity();
        access.AddAccessRule(new(User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        access.AddAccessRule(new(Administrators, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        return EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out _, access);
    }

    public static Mutex CreateInstance(out bool first)
    {
        var access = new MutexSecurity();
        access.AddAccessRule(new(User, MutexRights.FullControl, AccessControlType.Allow));
        access.AddAccessRule(new(Administrators, MutexRights.FullControl, AccessControlType.Allow));
        return MutexAcl.Create(true, Instance, out first, access);
    }

    /// <summary>False when nobody has created it.</summary>
    public static bool Set(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var signal)) return false;
        using (signal) return signal.Set();
    }

    public static bool Running()
    {
        if (!Mutex.TryOpenExisting(Instance, out var instance)) return false;
        instance.Dispose();
        return true;
    }

    private static SecurityIdentifier User { get { using var me = WindowsIdentity.GetCurrent(); return me.User!; } }
    private static SecurityIdentifier Administrators => new(WellKnownSidType.BuiltinAdministratorsSid, null);
}
