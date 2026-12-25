using System.Xml.Linq;
using InputPilot.Core.Admin;

namespace InputPilot.Core.Tests;

public class AdminTests
{
    private const string User = "S-1-5-21-1-2-3-1001";

    [Fact]
    public void The_elevated_program_gets_only_harmless_variables_of_the_user()
    {
        var machine = new Dictionary<string, string> { ["Path"] = @"C:\Windows\system32", ["SystemRoot"] = @"C:\Windows", ["TEMP"] = @"C:\Windows\TEMP", ["USERNAME"] = "PC$" };
        var user = new Dictionary<string, string>
        {
            ["UserName"] = "andy", ["LOCALAPPDATA"] = @"C:\Users\andy\AppData\Local", ["PATH"] = @"C:\evil", ["SystemRoot"] = @"C:\evil",
            ["DOTNET_STARTUP_HOOKS"] = @"C:\evil.dll", ["CORECLR_ENABLE_PROFILING"] = "1", ["INPUTPILOT_DATA"] = @"C:\evil",
        };
        var result = ElevatedStart.Variables(machine, user);
        Assert.Equal(new Dictionary<string, string>
        {
            ["LOCALAPPDATA"] = @"C:\Users\andy\AppData\Local", ["Path"] = @"C:\Windows\system32", ["SystemRoot"] = @"C:\Windows", ["USERNAME"] = "andy",
        }, new Dictionary<string, string>(result)); // the TEMP folder of SYSTEM is not passed on either
    }

    [Fact]
    public void The_task_runs_only_the_protected_program_and_the_user_cannot_change_it()
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var task = XDocument.Parse(AdminTask.Xml(@"C:\Program Files\A & B\InputPilot.exe", User)).Root!;
        Assert.Equal(@"C:\Program Files\A & B\InputPilot.exe", task.Descendants(ns + "Command").Single().Value);
        Assert.Equal($"--start-for {User}", task.Descendants(ns + "Arguments").Single().Value);
        Assert.Empty(task.Descendants(ns + "Triggers"));
        Assert.EndsWith($"(A;;GRGX;;;{User})", AdminTask.Access(User));
    }

    [Theory]
    [InlineData]
    [InlineData("--minimized")]
    [InlineData("--start-for")]
    public void Other_arguments_are_not_a_request_to_start_elevated(params string[] args) => Assert.False(ElevatedStart.RunIfRequested(args));
}
