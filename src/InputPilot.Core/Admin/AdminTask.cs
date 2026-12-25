using System.Security;

namespace InputPilot.Core.Admin;

/// <summary>
/// The scheduled task that starts the program elevated without a UAC prompt. It runs as SYSTEM only for a moment, to
/// start the program for the user (see <see cref="ElevatedStart"/>). The user may read and run it, but not change it.
/// </summary>
public static class AdminTask
{
    private const int CreateOrUpdate = 6, ServiceAccount = 5;

    private static string Name(string user) => "InputPilot " + user;

    /// <summary>Administrators and SYSTEM: full access. The user: read and run.</summary>
    internal static string Access(string user) => $"O:BAG:BAD:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;GRGX;;;{user})";

    internal static string Xml(string exe, string user) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Author>InputPilot</Author></RegistrationInfo>
          <Principals><Principal id="System"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT1M</ExecutionTimeLimit>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="System"><Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>{ElevatedStart.Argument} {user}</Arguments></Exec></Actions>
        </Task>
        """;

    public static void Register(string exe, string user) =>
        Folder().RegisterTask(Name(user), Xml(exe, user), CreateOrUpdate, null, null, ServiceAccount, Access(user));

    public static void Start(string user) => Folder().GetTask(Name(user)).Run(null);

    public static void Delete(string user)
    {
        try { Folder().DeleteTask(Name(user), 0); }
        catch (FileNotFoundException) { }
    }

    private static dynamic Folder()
    {
        // By class id, not by name: names can be redefined per user.
        dynamic service = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("0F87369F-A4E5-4CFC-BD3E-73E6154572DD"))!)!;
        service.Connect();
        return service.GetFolder("\\");
    }
}
