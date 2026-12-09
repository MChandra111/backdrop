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

        Application.Run(new BackdropContext());
        Log.Info("Exited.");
    }
}
