using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace Backdrop.Host;

/// <summary>Settings → Sky → Preview: shows an evening or a weather picture at any time of day.</summary>
internal enum SkyPreview
{
    Tonight,
    SampleGood,
    SampleBad,
    SampleOffline,
    WeatherRainLater,
    WeatherClear,
    WeatherRain,
    WeatherStorm,
    WeatherSnow,
    WeatherFog,
    WeatherWind,
    WeatherNight,
    WeatherOffline,
}

/// <summary>
/// Feeds the Sky widget. 18:00–22:00: "evening" (stargazing verdict), else "weather" (the picture from
/// WeatherService). The spots' forecast is fetched at 18, 19, 20 and 21:00 by one one-shot timer, re-armed on
/// resume and clock changes; nothing is fetched while no monitor shows the widget or home isn't set.
/// All members run on the UI thread.
/// </summary>
internal sealed class StargazingService : IDisposable
{
    private const int FirstHour = 18, LastFetchHour = 21, EndHour = 22, NightEndHour = SkyEvents.NightEndsHour;
    private static readonly TimeSpan s_maxAge = TimeSpan.FromHours(2);
    private static readonly int[] s_retryMinutes = [2, 10];

    private readonly Func<StargazingSettings> _settings;
    private readonly Func<bool> _widgetShown;
    private readonly Action _saveConfig;
    private readonly Func<WeatherPicture> _weather;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly System.Windows.Forms.Timer _retryTimer = new();
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 5 * 60_000 };
    private IReadOnlyDictionary<string, IReadOnlyList<SkyHour>> _forecasts = new Dictionary<string, IReadOnlyList<SkyHour>>();
    private DateTimeOffset? _fetchedAt;
    private bool _fetching;
    private bool _again; // settings changed while a fetch was running
    private int _failures;
    private DateTimeOffset _failedSlot;
    private SkyPreview? _preview;
    private bool _disposed;

    public StargazingService(Func<StargazingSettings> settings, Func<bool> widgetShown, Action saveConfig,
        Func<WeatherPicture> weather)
    {
        _settings = settings;
        _widgetShown = widgetShown;
        _saveConfig = saveConfig;
        _weather = weather;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Backdrop/1.0");
        _timer.Tick += (_, _) => Update("timer");
        _retryTimer.Tick += (_, _) =>
        {
            _retryTimer.Stop();
            Update("retry");
        };
        _previewTimer.Tick += (_, _) => SetPreview(null);
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    /// <summary>There is something new to show: push <see cref="Payload"/> to the pages.</summary>
    public event EventHandler? Changed;

    /// <summary>The stargazing hours: the widget is the evening view's, and no weather is fetched.</summary>
    public static bool IsEvening(DateTimeOffset t) => t.Hour is >= FirstHour and < EndHour;

    /// <summary>The scheduled update the given evening moment belongs to (hours outside it count as the last one).</summary>
    private static DateTimeOffset Slot(DateTimeOffset t) =>
        new(t.Year, t.Month, t.Day, Math.Min(t.Hour, LastFetchHour), 0, 0, t.Offset);

    /// <summary>Home or spots changed: what we know may be for other places.</summary>
    public void SettingsChanged()
    {
        _forecasts = new Dictionary<string, IReadOnlyList<SkyHour>>();
        _fetchedAt = null;
        _failures = 0;
        _again = _fetching;
        Update("settings");
    }

    public void SetPreview(SkyPreview? preview)
    {
        _previewTimer.Stop();
        _preview = preview;
        if (preview is not null)
        {
            _previewTimer.Start();
        }

        Update(preview is null ? "preview over" : $"preview {preview}");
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
        bool wanted = _widgetShown() && _settings().HasHome && (IsEvening(now) || _preview == SkyPreview.Tonight);
        bool due = _fetchedAt is not { } at || at < (IsEvening(now) ? Slot(now) : now - s_maxAge);
        if (wanted && due && !_fetching && !GaveUp(now))
        {
            _retryTimer.Stop();
            _fetching = true;
            Changed?.Invoke(this, EventArgs.Empty);
            try
            {
                await LookUpMissingDrivesAsync();
                await FetchForecastAsync(now);
                _failures = 0;
                Log.Info($"Stargazing: forecast updated for {_forecasts.Count} spot(s) ({reason}).");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException
                or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException)
            {
                RetryLater(now, ex);
            }

            _fetching = false;
            if (_disposed)
            {
                return;
            }

            if (_again)
            {
                _again = false;
                SettingsChanged();
                return;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Out of retries for this hour: wait for the next scheduled update.</summary>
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
        // Type only: messages could quote a request, and requests hold places.
        Log.Info($"Stargazing: forecast failed ({ex.GetType().Name}), attempt {_failures} this hour.");
        if (_failures <= s_retryMinutes.Length)
        {
            _retryTimer.Interval = s_retryMinutes[_failures - 1] * 60_000;
            _retryTimer.Start();
        }
    }

    /// <summary>One one-shot timer to the next thing that changes: an hourly update, the end of the
    /// evening, or (for the sky events' day count) the end of the night at 07:00.</summary>
    private void ArmTimer(DateTimeOffset now)
    {
        _timer.Stop();
        var local = now.DateTime;
        var next = local.Hour < NightEndHour ? local.Date.AddHours(NightEndHour)
            : local.Hour < FirstHour ? local.Date.AddHours(FirstHour)
            : local.Hour < EndHour ? local.Date.AddHours(local.Hour + 1)
            : local.Date.AddDays(1);
        // +2 s so the tick lands just past the hour, not a hair before it. Late after sleep is
        // fine: resume re-arms anyway.
        _timer.Interval = (int)Math.Clamp((next - local).TotalMilliseconds + 2000, 1000, int.MaxValue);
        _timer.Start();
    }

    /// <summary>Asks for routes only where none is saved yet, i.e. once per home/spot. A failure is not
    /// an error: the estimate is used, and the next hourly update tries again.</summary>
    private async Task LookUpMissingDrivesAsync()
    {
        var settings = _settings();
        var missing = settings.AllSpots().Where(s => !settings.DriveMinutes.ContainsKey(StargazingSettings.DriveKey(s))).ToList();
        if (missing.Count == 0 || settings is not { HomeLat: { } lat, HomeLon: { } lon })
        {
            return;
        }

        try
        {
            var minutes = await RouteLookup.DriveMinutesAsync((lat, lon), missing);
            if (settings != _settings())
            {
                return; // Settings were saved meanwhile; these may be for the old home
            }

            for (int i = 0; i < missing.Count; i++)
            {
                // No road there: remember it as out of reach, so home isn't sent again every hour.
                settings.DriveMinutes[StargazingSettings.DriveKey(missing[i])] = minutes[i] ?? StargazingSettings.Unreachable;
            }

            _saveConfig();
            Log.Info($"Stargazing: {minutes.Count(m => m is not null)} of {missing.Count} drive time(s) looked up.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // WebView2 can fail in many COM-flavoured ways; none of them should stop the forecast.
            Log.Info($"Stargazing: drive time lookup failed ({ex.GetType().Name}); using estimates.");
        }
    }

    private List<Reachable> Reachables()
    {
        var settings = _settings();
        return settings is not { HomeLat: { } lat, HomeLon: { } lon } ? [] : settings.AllSpots().Select(s =>
            settings.DriveMinutes.TryGetValue(StargazingSettings.DriveKey(s), out int m)
                ? new Reachable(s, m, Estimated: false)
                : new Reachable(s, Stargazing.EstimateDrive(lat, lon, s.Lat, s.Lon), Estimated: true)).ToList();
    }

    private int MaxDrive(DateTimeOffset evening) =>
        Stargazing.IsWeekend(evening) ? _settings().WeekendMaxMinutes : _settings().WeeknightMaxMinutes;

    /// <summary>Open-Meteo, one request for all spots within tonight's drive limit. Never sends home.</summary>
    private async Task FetchForecastAsync(DateTimeOffset now)
    {
        var spots = Reachables().Where(r => r.DriveMinutes <= MaxDrive(now) && r.Spot.Darkness >= Stargazing.MinDarkness)
            .Select(r => r.Spot).ToList();
        var forecasts = new Dictionary<string, IReadOnlyList<SkyHour>>();
        if (spots.Count > 0)
        {
            string List(Func<StarSpot, double> pick) =>
                string.Join(",", spots.Select(s => pick(s).ToString("0.####", CultureInfo.InvariantCulture)));
            string json = await _http.GetStringAsync("https://api.open-meteo.com/v1/forecast"
                + $"?latitude={List(s => s.Lat)}&longitude={List(s => s.Lon)}"
                + "&hourly=cloud_cover,visibility,wind_speed_10m,precipitation&timeformat=unixtime&past_hours=1&forecast_hours=32");
            using var doc = JsonDocument.Parse(json);
            // One place gives an object, several give an array in the order asked.
            var places = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
            if (places.Count != spots.Count)
            {
                throw new FormatException("unexpected number of forecasts");
            }

            for (int i = 0; i < spots.Count; i++)
            {
                forecasts[spots[i].Id] = ParseHours(places[i].GetProperty("hourly"));
            }
        }

        _forecasts = forecasts;
        _fetchedAt = DateTimeOffset.Now;
    }

    private static List<SkyHour> ParseHours(JsonElement hourly)
    {
        var time = hourly.GetProperty("time");
        double? Value(string name, int i) =>
            hourly.GetProperty(name)[i] is { ValueKind: JsonValueKind.Number } v ? v.GetDouble() : null;
        return Enumerable.Range(0, time.GetArrayLength()).Select(i => new SkyHour(
            DateTimeOffset.FromUnixTimeSeconds(time[i].GetInt64()),
            Value("cloud_cover", i), Value("visibility", i), Value("wind_speed_10m", i), Value("precipitation", i))).ToList();
    }

    /// <summary>{type:"sky", answer, events, eventsRanOut}: tonight's answer plus the sky events of the
    /// next week, which show at any hour and don't need a home or the network.</summary>
    public object Payload()
    {
        var now = DateTime.Now;
        return new
        {
            type = "sky",
            answer = WeatherNow()?.Payload ?? Answer(),
            events = SkyEvents.Upcoming(now).Select(e => new
            {
                name = e.Event.Name,
                detail = e.Event.Detail,
                night = e.Event.Night.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                daysLeft = e.DaysLeft,
            }),
            eventsRanOut = SkyEvents.RanOut(now),
        };
    }

    /// <summary>The weather hints in the wallpaper's own scene; none while the evening view is shown.</summary>
    public object Scene() => WeatherNow()?.Scene ?? WeatherPicture.NoScene;

    /// <summary>The weather picture if it is the weather's turn (or its preview), else null.</summary>
    private WeatherPicture? WeatherNow()
    {
        var now = DateTimeOffset.Now;
        return _preview is { } preview ? Weather.Sample(preview, now, Weather.RegionUsesFahrenheit)
            : IsEvening(now) ? null
            : _weather();
    }

    /// <summary>
    /// The stargazing part, computed for this very moment ("leave now" means now) from the saved
    /// forecast. mode "evening" with a status: no-home | no-spot | loading |
    /// offline | yes | no. Holds only the suggested spot: never home, coordinates or the other spots.
    /// </summary>
    private object Answer()
    {
        var now = DateTimeOffset.Now;
        bool preview = _preview is not null;
        object Status(string status) => new { mode = "evening", preview, status };
        var sevenToday = new DateTimeOffset(now.Date.AddHours(19));
        if (_preview is SkyPreview.SampleGood or SkyPreview.SampleBad)
        {
            return Sample(sevenToday, good: _preview == SkyPreview.SampleGood);
        }

        if (_preview == SkyPreview.SampleOffline)
        {
            return Status("offline");
        }

        if (!_settings().HasHome)
        {
            return Status("no-home");
        }

        // The preview looks at tonight as if it were 7 PM; in the evening itself it's simply now.
        var at = IsEvening(now) || now.Hour >= EndHour ? now : sevenToday;
        if (_fetchedAt is not { } fetched || now - fetched > s_maxAge)
        {
            return Status(_fetching ? "loading" : "offline");
        }

        return Stargazing.Best(Reachables(), _forecasts, at, MaxDrive(at)) is { } trip
            ? Describe(trip, at, fetched, preview)
            : Status("no-spot");
    }

    private static object Describe(Trip trip, DateTimeOffset now, DateTimeOffset fetched, bool preview) => new
    {
        mode = "evening",
        preview,
        status = trip.Good ? "yes" : trip.Issues.Contains(Issue.NoForecast) ? "offline" : "no",
        spot = trip.To.Spot.Name,
        driveMinutes = trip.To.DriveMinutes,
        estimated = trip.To.Estimated,
        roundTripMinutes = 2 * trip.To.DriveMinutes + Stargazing.GazeMinutes,
        gazeMinutes = Stargazing.GazeMinutes,
        leaveNow = trip.Leave == now,
        leaveAt = trip.Leave.ToUnixTimeMilliseconds(),
        homeAt = trip.Home.ToUnixTimeMilliseconds(),
        homeBy = Stargazing.HomeBy(trip.Leave).ToUnixTimeMilliseconds(),
        cloud = trip.Cloud is { } c ? Math.Round(c) : (double?)null,
        moonLit = Math.Round(trip.MoonLit * 100),
        moonUp = trip.MoonUp,
        moonSets = trip.MoonSets?.ToUnixTimeMilliseconds(),
        issues = trip.Issues.Select(i => i.ToString().ToLowerInvariant()),
        forecastAt = fetched.ToUnixTimeMilliseconds(),
    };

    private static object Sample(DateTimeOffset now, bool good)
    {
        var spot = new Reachable(new StarSpot("sample", "Sample Lake", 0, 0, 21.4), 70, Estimated: false);
        var drive = TimeSpan.FromMinutes(70);
        var leaveSpot = now + drive + TimeSpan.FromMinutes(Stargazing.GazeMinutes);
        var trip = new Trip(spot, now, now + drive, leaveSpot, leaveSpot + drive, good ? 4 : 78, good ? 0.08 : 0.82,
            MoonUp: !good, MoonSets: good ? null : now.Date.AddHours(25), good ? [] : [Issue.Cloud, Issue.Moon]);
        return Describe(trip, now, now, preview: true);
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
        _previewTimer.Dispose();
        _http.Dispose();
    }
}
