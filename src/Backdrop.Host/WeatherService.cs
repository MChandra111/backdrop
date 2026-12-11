using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace Backdrop.Host;

/// <summary>
/// The forecast for home behind the Sky widget's weather picture, shown outside the stargazing hours.
/// Updated once an hour by one one-shot timer, re-armed on resume and clock changes; nothing is fetched
/// from 18:00 to 23:00, without a home, or while no monitor shows the widget.
/// All members run on the UI thread.
/// </summary>
internal sealed class WeatherService : IDisposable
{
    private static readonly TimeSpan s_maxAge = TimeSpan.FromHours(2);
    private static readonly int[] s_retryMinutes = [2, 10];

    private readonly Func<StargazingSettings> _settings;
    private readonly Func<bool> _widgetShown;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly System.Windows.Forms.Timer _retryTimer = new();
    private WeatherForecast? _forecast;
    private (double Lat, double Lon) _forecastFor; // the home it was fetched for
    private bool _fetching;
    private int _failures;
    private DateTimeOffset _failedSlot;
    private bool _disposed;

    public WeatherService(Func<StargazingSettings> settings, Func<bool> widgetShown)
    {
        _settings = settings;
        _widgetShown = widgetShown;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Backdrop/1.0");
        _timer.Tick += (_, _) => Update("timer");
        _retryTimer.Tick += (_, _) =>
        {
            _retryTimer.Stop();
            Update("retry");
        };
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    /// <summary>The picture may look different now.</summary>
    public event EventHandler? Changed;

    /// <summary>The full hour the given moment belongs to; each gets one update.</summary>
    private static DateTimeOffset Slot(DateTimeOffset t) => new(t.Year, t.Month, t.Day, t.Hour, 0, 0, t.Offset);

    /// <summary>If home moved, what we know is another place's weather.</summary>
    public void SettingsChanged()
    {
        var settings = _settings();
        if (settings.HomeLat != _forecastFor.Lat || settings.HomeLon != _forecastFor.Lon)
        {
            _forecast = null;
            _failures = 0;
        }

        Update("settings");
    }

    /// <summary>Re-arms the timer, fetches if this hour's update is missing, and raises Changed.</summary>
    public async void Update(string reason)
    {
        if (_disposed)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        ArmTimer(now);
        var settings = _settings();
        if (!_fetching && _widgetShown() && !StargazingService.IsEvening(now)
            && settings is { HomeLat: { } lat, HomeLon: { } lon }
            // "!=" rather than "<": after the clock was set back, a forecast from "later" is replaced too.
            && (_forecast is null || Slot(_forecast.FetchedAt) != Slot(now)) && !GaveUp(now))
        {
            _retryTimer.Stop();
            _fetching = true;
            Changed?.Invoke(this, EventArgs.Empty);
            WeatherForecast? fetched = null;
            try
            {
                fetched = await FetchAsync(lat, lon);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException)
            {
                RetryLater(now, ex);
            }

            _fetching = false;
            if (_disposed)
            {
                return;
            }

            var current = _settings();
            if (current.HomeLat != lat || current.HomeLon != lon)
            {
                SettingsChanged(); // moved while the request was running: that answer is for the old home
                return;
            }

            if (fetched is not null)
            {
                _forecast = fetched;
                _forecastFor = (lat, lon);
                _failures = 0;
                Log.Info($"Weather: forecast updated ({reason}).");
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The picture for this very moment, from the saved forecast (no download). A forecast
    /// older than two hours counts as none: better no picture than yesterday's sun.</summary>
    public WeatherPicture Picture()
    {
        if (_settings() is not { HomeLat: { } lat, HomeLon: { } lon })
        {
            return WeatherPicture.Empty("no-home");
        }

        var now = DateTimeOffset.Now;
        var age = now - _forecast?.FetchedAt;
        // A little negative is fine (the clock was nudged); hours into the future isn't.
        var picture = age > TimeSpan.FromMinutes(-5) && age <= s_maxAge
            ? Weather.Picture(_forecast!, now, lat, lon, Weather.RegionUsesFahrenheit)
            : null;
        return picture ?? WeatherPicture.Empty(_fetching ? "loading" : "offline");
    }

    /// <summary>Out of retries for this hour: wait for the next full hour.</summary>
    private bool GaveUp(DateTimeOffset now) => _failures > 0 && _failedSlot == Slot(now)
        && (_failures > s_retryMinutes.Length || _retryTimer.Enabled);

    private void RetryLater(DateTimeOffset now, Exception ex)
    {
        if (_disposed)
        {
            return;
        }

        _failures = _failedSlot == Slot(now) ? _failures + 1 : 1;
        _failedSlot = Slot(now);
        // Type only: messages could quote the request, and the request holds home.
        Log.Info($"Weather: forecast failed ({ex.GetType().Name}), attempt {_failures} this hour.");
        if (_failures <= s_retryMinutes.Length)
        {
            _retryTimer.Interval = s_retryMinutes[_failures - 1] * 60_000;
            _retryTimer.Start();
        }
    }

    private void ArmTimer(DateTimeOffset now)
    {
        _timer.Stop();
        // +2 s so the tick lands just past the hour, not a hair before it.
        _timer.Interval = (int)Math.Clamp((Slot(now).AddHours(1) - now).TotalMilliseconds + 2000, 1000, 3_700_000);
        _timer.Start();
    }

    /// <summary>Open-Meteo, one place. Coordinates arrive here already rounded to about 1 km
    /// (StargazingSettings.Normalized). The owner approved sending home this way in Phase 12.</summary>
    private async Task<WeatherForecast> FetchAsync(double lat, double lon)
    {
        const string fields = "temperature_2m,weather_code,cloud_cover,wind_speed_10m,wind_gusts_10m";
        // 12 hours are drawn; the spare ones cover a forecast that is up to two hours old.
        string json = await _http.GetStringAsync("https://api.open-meteo.com/v1/forecast"
            + string.Create(CultureInfo.InvariantCulture, $"?latitude={lat:0.##}&longitude={lon:0.##}")
            + $"&current={fields}&hourly={fields}&timeformat=unixtime&forecast_hours={Weather.HoursShown + 3}");
        return Parse(json, DateTimeOffset.Now);
    }

    public static WeatherForecast Parse(string json, DateTimeOffset fetchedAt)
    {
        using var doc = JsonDocument.Parse(json);
        var hourly = doc.RootElement.GetProperty("hourly");
        var hours = Enumerable.Range(0, hourly.GetProperty("time").GetArrayLength()).Select(i => Hour(name => hourly.GetProperty(name)[i])).ToList();
        var current = doc.RootElement.TryGetProperty("current", out var c) ? Hour(name => c.GetProperty(name)) : null;
        return new WeatherForecast(fetchedAt, hours, current);

        static WeatherHour Hour(Func<string, JsonElement> get) => new(
            DateTimeOffset.FromUnixTimeSeconds(get("time").GetInt64()), get("temperature_2m").GetDouble(),
            get("weather_code").GetInt32(), get("cloud_cover").GetDouble(), get("wind_speed_10m").GetDouble(),
            get("wind_gusts_10m") is { ValueKind: JsonValueKind.Number } g ? g.GetDouble() : 0); // not every model has gusts
    }

    private void OnTimeChanged(object? sender, EventArgs e) => Update("clock changed");

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            // The network is often not back yet; the first retry two minutes later covers that.
            Update("resume");
        }
    }

    public void Dispose()
    {
        _disposed = true;
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Dispose();
        _retryTimer.Dispose();
        _http.Dispose();
    }
}
