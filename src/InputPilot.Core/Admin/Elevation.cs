using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace InputPilot.Core.Admin;

/// <summary>Default: UAC is off or the user is no administrator. Full and Limited are the two sides of an administrator with UAC.</summary>
public enum ElevationType { Default = 1, Full, Limited }

public static class Elevation
{
    public static ElevationType Current { get; } = Read();

    private static ElevationType Read()
    {
        if (!OperatingSystem.IsWindows()) return ElevationType.Default; // the unit tests
        using var me = WindowsIdentity.GetCurrent();
        return GetTokenInformation(me.AccessToken, 18, out int type, sizeof(int), out _) ? (ElevationType)type : throw new Win32Exception();
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out int value, int size, out int needed);
}

/// <summary>
/// File access in folders that any program of the user can change. An elevated process does it with the rights the user
/// has without elevation, otherwise a link planted there could make it overwrite a protected file.
/// </summary>
public static class UserFiles
{
    private static readonly SafeAccessTokenHandle? Limited = Elevation.Current == ElevationType.Full ? CreateLimited() : null;

    public static void Run(Action work)
    {
        if (Limited is null) work();
        else WindowsIdentity.RunImpersonated(Limited, work);
    }

    public static T Run<T>(Func<T> work) => Limited is null ? work() : WindowsIdentity.RunImpersonated(Limited, work);

    /// <summary>This process's own token without the administrator group and its privileges, at medium integrity.</summary>
    private static unsafe SafeAccessTokenHandle CreateLimited()
    {
        using var me = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate | TokenAccessLevels.AssignPrimary | TokenAccessLevels.AdjustDefault);
        if (!CreateRestrictedToken(me.AccessToken, 4 /* LUA_TOKEN */, 0, 0, 0, 0, 0, 0, out var token)) throw new Win32Exception();
        Set(4 /* TokenOwner */, me.User!, 0); // new files belong to the user, not to the administrators
        Set(25 /* TokenIntegrityLevel */, new SecurityIdentifier(WellKnownSidType.WinMediumLabelSid, null), 0x20);
        return token;

        void Set(int kind, SecurityIdentifier sid, nint attributes)
        {
            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            fixed (byte* pinned = bytes)
            {
                nint* value = stackalloc nint[2] { (nint)pinned, attributes }; // TOKEN_MANDATORY_LABEL; TOKEN_OWNER is its first half
                if (!SetTokenInformation(token, kind, value, (attributes == 0 ? 1 : 2) * sizeof(nint))) throw new Win32Exception();
            }
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CreateRestrictedToken(SafeAccessTokenHandle token, uint flags, int disable, nint disabled, int remove, nint removed, int restrict, nint restricted, out SafeAccessTokenHandle result);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern unsafe bool SetTokenInformation(SafeAccessTokenHandle token, int kind, void* value, int size);
}
