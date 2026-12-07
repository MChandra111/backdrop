namespace Backdrop.Host;

internal static class Program
{
    // WinForms (and later WebView2 + COM-based shell APIs) require a single-threaded apartment.
    [STAThread]
    private static void Main()
    {
        // Must run before any window is created; matches the app.manifest setting.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.Run(new HelloForm());
    }
}
