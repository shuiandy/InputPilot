using InputPilot.Core.Terminal;
using InputPilot.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace InputPilot;

public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (ConsoleScreens.RunIfRequested(args) || UpdateInstall.RunIfRequested(args)) return;
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}
