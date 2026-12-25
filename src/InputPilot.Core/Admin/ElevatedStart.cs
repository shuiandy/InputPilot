using System.Collections;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace InputPilot.Core.Admin;

/// <summary>
/// What the scheduled task runs, as SYSTEM: starts this same program elevated in the user's session, with an environment
/// of its own. A task that ran as the user would pass on the user's variables, and some of those (such as DOTNET_ and
/// CORECLR_ ones) make .NET load any library into the elevated program before its first line runs.
/// </summary>
public static class ElevatedStart
{
    internal const string Argument = "--start-for";
    private static readonly string[] FromUser = ["USERNAME", "USERDOMAIN", "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "APPDATA", "LOCALAPPDATA", "TEMP", "TMP"];

    /// <summary>Call early in Main. True means this process was only the starter and has done its work.</summary>
    public static bool RunIfRequested(string[] args)
    {
        if (args.Length != 2 || args[0] != Argument) return false;
        using var me = WindowsIdentity.GetCurrent();
        if (!me.IsSystem) { Environment.ExitCode = 5; return true; }
        try { Start(Environment.ProcessPath!, new SecurityIdentifier(args[1])); }
        catch (Exception e) when (e is Win32Exception or ArgumentException) // the task's last result shows the code
        {
            Environment.ExitCode = e is Win32Exception win ? win.NativeErrorCode : 87;
        }
        return true;
    }

    /// <summary>The machine's variables, plus only those of the user that say where the user's folders are.</summary>
    internal static SortedDictionary<string, string> Variables(IReadOnlyDictionary<string, string> machine, IReadOnlyDictionary<string, string> user)
    {
        var result = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in machine) result[name] = value;
        foreach (string name in FromUser)
        {
            result.Remove(name);
            if (user.FirstOrDefault(v => v.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } own) result[name] = own.Value;
        }
        return result;
    }

    private static void Start(string exe, SecurityIdentifier user)
    {
        using var token = Elevated(user);
        string block = string.Concat(Variables(Own(), Block(token)).Select(v => $"{v.Key}={v.Value}\0")) + "\0";
        var startup = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
        if (!CreateProcessAsUserW(token, exe, new StringBuilder($"\"{exe}\" --minimized"), 0, 0, false, 0x400 /* Unicode environment */,
            block, Environment.SystemDirectory, ref startup, out var process)) throw new Win32Exception();
        CloseHandle(process.hThread);
        CloseHandle(process.hProcess);
    }

    /// <summary>The elevated side of the user's logon. Only SYSTEM can get one that starts programs.</summary>
    private static SafeAccessTokenHandle Elevated(SecurityIdentifier user)
    {
        if (!WTSEnumerateSessionsW(0, 0, 1, out nint list, out int count)) throw new Win32Exception();
        try
        {
            int size = Marshal.SizeOf<WTS_SESSION_INFO>();
            // State 0 is the session in use; others can be locked in the background.
            foreach (var session in Enumerable.Range(0, count).Select(i => Marshal.PtrToStructure<WTS_SESSION_INFO>(list + i * size)).OrderBy(s => s.State))
            {
                if (!WTSQueryUserToken(session.SessionId, out var token)) continue; // nobody is signed in there
                using (token)
                {
                    using var identity = new WindowsIdentity(token.DangerousGetHandle());
                    if (identity.User != user) continue;
                    if (!GetTokenInformation(token, 19 /* TokenLinkedToken */, out nint linked, nint.Size, out _)) throw new Win32Exception();
                    using var full = new SafeAccessTokenHandle(linked);
                    if (!DuplicateTokenEx(full, 0x02000000 /* MAXIMUM_ALLOWED */, 0, 2, 1 /* primary */, out var primary)) throw new Win32Exception();
                    return primary;
                }
            }
        }
        finally { WTSFreeMemory(list); }
        throw new Win32Exception(1312); // no such logon session
    }

    private static Dictionary<string, string> Own() =>
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(v => (string)v.Key, v => (string)v.Value!);

    private static Dictionary<string, string> Block(SafeAccessTokenHandle token)
    {
        if (!CreateEnvironmentBlock(out nint block, token, false)) throw new Win32Exception();
        try
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (nint at = block; Marshal.PtrToStringUni(at) is { Length: > 0 } line; at += (line.Length + 1) * 2)
                if (line.IndexOf('=', 1) is > 0 and var split) result[line[..split]] = line[(split + 1)..];
            return result;
        }
        finally { DestroyEnvironmentBlock(block); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PROCESS_INFORMATION { public nint hProcess, hThread; public int dwProcessId, dwThreadId; }
    [StructLayout(LayoutKind.Sequential)] private struct WTS_SESSION_INFO { public int SessionId; public nint Name; public int State; }

    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSEnumerateSessionsW(nint server, int reserved, int version, out nint sessions, out int count);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint memory);
    [DllImport("wtsapi32.dll", SetLastError = true)] private static extern bool WTSQueryUserToken(int session, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, out nint value, int size, out int needed);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, nint attributes, int level, int type, out SafeAccessTokenHandle result);
    [DllImport("userenv.dll", SetLastError = true)] private static extern bool CreateEnvironmentBlock(out nint block, SafeAccessTokenHandle token, bool inherit);
    [DllImport("userenv.dll")] private static extern bool DestroyEnvironmentBlock(nint block);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessAsUserW(SafeAccessTokenHandle token, string exe, StringBuilder command, nint processAttributes, nint threadAttributes, bool inherit, uint flags,
        [MarshalAs(UnmanagedType.LPWStr)] string environment, string folder, ref STARTUPINFO startup, out PROCESS_INFORMATION process);
}
