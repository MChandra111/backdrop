using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace Backdrop.Host;

/// <summary>
/// Startup check for the Evergreen WebView2 runtime. We don't bundle the runtime (~150 MB);
/// Win10 machines normally have it via Edge updates, but it can be missing on stripped images.
/// </summary>
internal static class WebView2Check
{
    // Microsoft's official WebView2 download page (Evergreen bootstrapper / installers).
    private const string DownloadPage = "https://developer.microsoft.com/microsoft-edge/webview2/";

    /// <returns>true if the runtime is installed and the app can continue.</returns>
    public static bool EnsureAvailable(bool simulateMissing)
    {
        string? version = null;
        if (!simulateMissing)
        {
            try
            {
                version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            }
            catch (WebView2RuntimeNotFoundException)
            {
            }
        }

        if (!string.IsNullOrEmpty(version))
        {
            return true;
        }

        var answer = MessageBox.Show(
            "Backdrop needs the Microsoft Edge WebView2 Runtime, which isn't installed.\n\n" +
            "Open the Microsoft download page now? (Install the \"Evergreen Bootstrapper\", then start Backdrop again.)",
            "Backdrop — WebView2 Runtime missing",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (answer == DialogResult.Yes)
        {
            try
            {
                // UseShellExecute=true hands the URL to the user's default browser.
                Process.Start(new ProcessStartInfo(DownloadPage) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                MessageBox.Show($"Couldn't open a browser. Please visit:\n{DownloadPage}", "Backdrop");
            }
        }

        return false;
    }
}
