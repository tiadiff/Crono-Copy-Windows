using System;
using System.Threading;
using System.Windows.Forms;

namespace CronoCopy;

static class Program
{
    private const string MutexName = @"Local\CronoCopy_SingleInstance_Mutex";
    private const string ShowEventName = @"Local\CronoCopy_ShowFlyout_Event";

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main()
    {
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        using var singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);

        if (!createdNew)
        {
            // Another instance is already running: signal it to open the flyout and exit
            showEvent.Set();
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApplicationContext(showEvent));
    }
}
