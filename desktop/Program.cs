using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace RabbitEars.Desktop;

// Replaces the XAML-generated Main (DISABLE_XAML_GENERATED_MAIN in the project) so a second launch
// can hand its activation to the running instance instead of opening a second window, and a second
// player, on the same sign-in.
public static class Program
{
    [STAThread]
    public static int Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        var instance = AppInstance.FindOrRegisterForKey("RabbitEars");
        if (!instance.IsCurrent)
        {
            // The launching process holds the foreground right; the running one needs it to raise its window.
            AllowSetForegroundWindow(checked((int)instance.ProcessId));
            RedirectActivationTo(instance, AppInstance.GetCurrent().GetActivatedEventArgs());
            return 0;
        }

        instance.Activated += (_, _) => App.Reactivate();
        Application.Start(callback =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread())
            );
            _ = new App();
        });
        return 0;
    }

    // The redirect is awaited off the STA thread, which waits with COM pumping: a blocked STA would
    // deadlock the call.
    private static void RedirectActivationTo(AppInstance instance, AppActivationArguments args)
    {
        var done = CreateEvent(IntPtr.Zero, true, false, null);
        _ = Task.Run(() =>
        {
            try
            {
                instance.RedirectActivationToAsync(args).AsTask().Wait();
            }
            finally
            {
                SetEvent(done);
            }
        });
        _ = CoWaitForMultipleObjects(0, 0xFFFFFFFF, 1, [done], out _);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr attributes, bool manualReset, bool initialState, string? name);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetEvent(IntPtr handle);

    [DllImport("ole32.dll")]
    private static extern uint CoWaitForMultipleObjects(uint flags, uint milliseconds, uint count, IntPtr[] handles, out uint index);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
