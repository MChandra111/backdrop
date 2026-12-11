using System.Runtime.CompilerServices;

namespace Backdrop.Host;

internal static class Program
{
    // WinForms (and later WebView2 + COM-based shell APIs) require a single-threaded apartment.
    [STAThread]
    private static void Main(string[] args)
    {
        // One instance per user session: a second copy would stack a second wallpaper window
        // and a second tray icon. "Local\" scopes the mutex to this logon session.
        using var mutex = new Mutex(initiallyOwned: true, @"Local\Backdrop.Host.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            return;
        }

        // Must run before any window is created; matches the app.manifest setting.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // A wallpaper app has no window to show an error dialog in sensibly: log UI-thread
        // exceptions and keep running instead of popping WinForms' "Unhandled exception" box.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error($"Unhandled UI exception:\n{e.Exception}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error($"Fatal exception:\n{e.ExceptionObject}");

        bool simulateMissing = args.Contains("--simulate-no-webview2", StringComparer.OrdinalIgnoreCase);
        if (!WebView2Check.EnsureAvailable(simulateMissing))
        {
            return;
        }

        Log.Info($"Starting (OS {Environment.OSVersion.Version}).");
        Notifier.RegisterIdentity(); // before any window: sets the process-wide AppUserModelID

        RunApp();
        ReleaseWebView2();
        Log.Info("Exited.");
    }

    // Its own, never-inlined method so that no local or temporary in Main still references the
    // context (and through it WebView2) when ReleaseWebView2 runs.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RunApp() => Application.Run(new BackdropContext());

    /// <summary>
    /// Lets go of every WebView2 COM object while the process is still healthy. Close() ends the
    /// browser side, but the .NET wrappers keep their COM references until they are finalised, and
    /// .NET runs no finalisers at exit. WebView2's client DLL then only cleans up while Windows
    /// unloads it: in composition hosting it ends its text-input (TSF) session, which calls into
    /// CoreMessaging after all other threads are gone → fail-fast 0xC0000602 on every quit that
    /// followed a click on the tray menu. The wrappers offer no Dispose, so a collection is the only way.
    /// </summary>
    private static void ReleaseWebView2()
    {
        // Two passes, not one: some of the objects are only held by others that are waiting to be
        // finalised, so they become collectable after the first pass. One pass still crashed.
        for (int pass = 0; pass < 2; pass++)
        {
            GC.Collect();
            // The objects live on this STA thread: waiting here also pumps the finaliser thread's
            // cross-thread COM Release calls.
            GC.WaitForPendingFinalizers();
        }
    }
}
