using System.Globalization;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Backdrop.Host;

/// <summary>
/// One-off drive times from home to the stargazing spots (OpenStreetMap's public OSRM server, no key).
/// The server only accepts TLS 1.3, which Windows 10's own TLS (used by HttpClient) can't speak as a
/// client, so the request goes through a short-lived invisible WebView2: Chromium brings its own TLS.
/// </summary>
internal static class RouteLookup
{
    private const string Server = "https://routing.openstreetmap.de/routed-car/table/v1/driving/";
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    /// <summary>One-way minutes per destination, null where no road was found. Throws on failure; the
    /// exception text never contains the request (it holds the home position).</summary>
    public static async Task<IReadOnlyList<int?>> DriveMinutesAsync((double Lat, double Lon) from, IReadOnlyList<StarSpot> to)
    {
        static string Point(double lat, double lon) => string.Create(CultureInfo.InvariantCulture, $"{lon:0.####},{lat:0.####}");
        string url = Server + Point(from.Lat, from.Lon) + ";" + string.Join(";", to.Select(s => Point(s.Lat, s.Lon)))
            + "?sources=0&annotations=duration";

        // Own user-data folder, not the wallpaper's: SmartScreen (which can report addresses to
        // Microsoft) is only off when every WebView2 sharing the folder turns it off. InPrivate
        // below keeps the request out of any on-disk history or cache.
        string userData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Backdrop", "RouteLookup");
        var environment = await CoreWebView2Environment.CreateAsync(null, userData);
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;

        // HWND_MESSAGE (-3) as the parent: a browser that never has a window on screen.
        var controller = await environment.CreateCoreWebView2ControllerAsync(new IntPtr(-3), options);
        try
        {
            var web = controller.CoreWebView2;
            web.Settings.IsReputationCheckingRequired = false;
            web.Settings.UserAgent = "Backdrop/1.0"; // the server's policy asks for an honest app name
            var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            web.WebMessageReceived += (_, e) => answer.TrySetResult(e.TryGetWebMessageAsString());
            web.ProcessFailed += (_, _) => answer.TrySetResult("");
            // fetch() from a blank page rather than navigating to the address.
            web.NavigateToString($$"""
                <script>
                  fetch({{JsonSerializer.Serialize(url)}}, { cache: "no-store", referrerPolicy: "no-referrer" })
                    .then(r => r.ok ? r.text() : "").catch(() => "").then(t => chrome.webview.postMessage(t));
                </script>
                """);
            return Parse(await answer.Task.WaitAsync(s_timeout), to.Count);
        }
        finally
        {
            controller.Close(); // ends its browser processes too (nothing else uses this folder)
        }
    }

    private static IReadOnlyList<int?> Parse(string json, int count)
    {
        if (json.Length == 0)
        {
            throw new HttpRequestException("no answer from the routing server");
        }

        using var doc = JsonDocument.Parse(json);
        // durations[0] = seconds from home to [home, spot 1, spot 2, …]; null = unreachable.
        var row = doc.RootElement.GetProperty("durations")[0];
        if (row.GetArrayLength() != count + 1)
        {
            throw new FormatException("unexpected number of drive times");
        }

        return row.EnumerateArray().Skip(1)
            .Select(d => d.ValueKind == JsonValueKind.Number ? (int?)Math.Max(1, (int)Math.Round(d.GetDouble() / 60)) : null).ToList();
    }
}
