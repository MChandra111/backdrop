using System.Globalization;

namespace Backdrop.Host;

internal enum WeatherKind
{
    Clear,
    Partly,
    Cloud,
    Fog,
    Rain,
    Storm,
    Snow,
}

internal enum Daylight
{
    Day,
    Twilight,
    Night,
}

/// <summary>One forecast hour as it comes from the service (°C, %, km/h; code = WMO weather code).</summary>
internal sealed record WeatherHour(DateTimeOffset At, double TempC, int Code, double Cloud, double Wind, double Gusts);

/// <summary>The hours from now on, plus the measured-now values that replace the first hour's forecast.</summary>
internal sealed record WeatherForecast(DateTimeOffset FetchedAt, IReadOnlyList<WeatherHour> Hours, WeatherHour? Current);

/// <summary>One hour as the widget draws it. <see cref="Moon"/>: the moon is above the horizon.</summary>
internal sealed record PictureHour(DateTimeOffset At, int Temp, WeatherKind Kind, bool Heavy, bool Windy, Daylight Light, bool Moon);

/// <summary>What the Sky widget draws outside the stargazing hours. Holds no place, only looks.</summary>
internal sealed record WeatherPicture(string Status, IReadOnlyList<PictureHour> Hours, double MoonLit, bool Waxing, bool Preview = false)
{
    public static WeatherPicture Empty(string status) => new(status, [], 0, true);

    /// <summary>The widget's answer, mode "weather"; status: ok | no-home | loading | offline.</summary>
    public object Payload => new
    {
        mode = "weather",
        preview = Preview,
        status = Status,
        moonLit = Math.Round(MoonLit, 2),
        waxing = Waxing,
        hours = Hours.Select(h => new
        {
            at = h.At.ToUnixTimeMilliseconds(),
            temp = h.Temp,
            kind = Name(h.Kind),
            heavy = h.Heavy,
            windy = h.Windy,
            light = Name(h.Light),
            moon = h.Moon,
        }),
    };

    /// <summary>{type:"scene"}: the soft hints behind the widgets; kind null = the plain scene.</summary>
    public object Scene => Hours.Count == 0 ? NoScene : new
    {
        type = "scene",
        kind = (string?)Name(Hours[0].Kind),
        heavy = Hours[0].Heavy,
        windy = Hours[0].Windy,
    };

    public static object NoScene { get; } = new { type = "scene", kind = (string?)null, heavy = false, windy = false };

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
}

/// <summary>Rules that turn forecast numbers into pictures. Pure: no clock, no network, no settings.</summary>
internal static class Weather
{
    public const int HoursShown = 12;
    private const double WindyKmh = 35, GustyKmh = 55;

    /// <summary>The next hours as pictures, or null if the forecast doesn't reach that far.</summary>
    public static WeatherPicture? Picture(WeatherForecast forecast, DateTimeOffset now, double lat, double lon, bool fahrenheit)
    {
        // The running hour counts as "now" until it is over.
        var hours = forecast.Hours.Where(h => h.At.AddHours(1) > now).Take(HoursShown).ToList();
        if (hours.Count < HoursShown || hours[0].At > now)
        {
            return null;
        }

        if (forecast.Current is { } current && current.At >= hours[0].At && current.At < hours[0].At.AddHours(1))
        {
            hours[0] = current with { At = hours[0].At };
        }

        var pictures = hours.Select((h, i) =>
        {
            // The sun and moon as they are now for the first hour, mid-hour for the others.
            var at = i == 0 ? now : h.At.AddMinutes(30);
            return new PictureHour(h.At, Degrees(h.TempC, fahrenheit), KindOf(h), IsHeavy(h.Code),
                h.Wind >= WindyKmh || h.Gusts >= GustyKmh, LightAt(SkyMath.SunAltitude(at, lat, lon)),
                SkyMath.MoonAltitude(at, lat, lon) > 0);
        }).ToList();
        double lit = SkyMath.MoonIllumination(now);
        return new WeatherPicture("ok", pictures, lit, SkyMath.MoonIllumination(now.AddHours(6)) > lit);
    }

    /// <summary>WMO codes as Open-Meteo uses them; cloud cover decides between the dry kinds, because
    /// codes 0–3 describe the same thing more coarsely.</summary>
    public static WeatherKind KindOf(WeatherHour h) => h.Code switch
    {
        >= 95 => WeatherKind.Storm,
        (>= 71 and <= 77) or 85 or 86 => WeatherKind.Snow,
        (>= 51 and <= 67) or (>= 80 and <= 82) => WeatherKind.Rain,
        45 or 48 => WeatherKind.Fog,
        _ => h.Cloud >= 75 ? WeatherKind.Cloud : h.Cloud >= 30 ? WeatherKind.Partly : WeatherKind.Clear,
    };

    private static bool IsHeavy(int code) => code is 65 or 67 or 75 or 81 or 82 or 86 or >= 95;

    /// <summary>Night from the end of civil twilight (sun 6° down); low sun colours the sky before that.</summary>
    public static Daylight LightAt(double sunAltitude) =>
        sunAltitude < -6 ? Daylight.Night : sunAltitude < 5 ? Daylight.Twilight : Daylight.Day;

    public static int Degrees(double celsius, bool fahrenheit) =>
        (int)Math.Round(fahrenheit ? celsius * 9 / 5 + 32 : celsius, MidpointRounding.AwayFromZero);

    /// <summary>Windows' own region decides the unit (only a few regions, like the US, use °F).</summary>
    public static bool RegionUsesFahrenheit => !RegionInfo.CurrentRegion.IsMetric;

    /// <summary>Made-up days for Settings → Sky → Preview; null for the previews that aren't weather.</summary>
    public static WeatherPicture? Sample(SkyPreview preview, DateTimeOffset now, bool fahrenheit)
    {
        // One letter per hour: c clear, p partly, o overcast, r rain, R heavy rain, t storm, s snow, f fog.
        (string Kinds, int Start, double First, double Peak, double Last, bool Windy)? day = preview switch
        {
            SkyPreview.WeatherRainLater => ("ccpporRrooop", 11, 20, 23, 12, false),
            SkyPreview.WeatherClear => ("cccccccccccc", 11, 21, 27, 15, false),
            SkyPreview.WeatherRain => ("RRrroopccccc", 11, 14, 17, 10, false),
            SkyPreview.WeatherStorm => ("tttRrrooppcc", 11, 19, 17, 12, false),
            SkyPreview.WeatherSnow => ("sssssoopcccc", 11, -1, 0, -6, false),
            SkyPreview.WeatherFog => ("fffopccccccc", 7, 7, 21, 15, false),
            SkyPreview.WeatherWind => ("ccppccppcccc", 11, 17, 19, 10, true),
            SkyPreview.WeatherNight => ("cccccpppcccc", 0, 11, 8, 18, false),
            _ => null,
        };
        if (preview == SkyPreview.WeatherOffline)
        {
            return WeatherPicture.Empty("offline") with { Preview = true };
        }

        if (day is not { } d)
        {
            return null;
        }

        var start = new DateTimeOffset(now.Date.AddHours(d.Start));
        var hours = d.Kinds.Select((c, i) =>
        {
            double temp = i <= 4 ? d.First + (d.Peak - d.First) * i / 4 : d.Peak + (d.Last - d.Peak) * (i - 4) / 7;
            int hour = (d.Start + i) % 24;
            var light = hour is >= 8 and < 18 ? Daylight.Day : hour is 7 or 18 ? Daylight.Twilight : Daylight.Night;
            var kind = char.ToLowerInvariant(c) switch
            {
                'p' => WeatherKind.Partly,
                'o' => WeatherKind.Cloud,
                'r' => WeatherKind.Rain,
                't' => WeatherKind.Storm,
                's' => WeatherKind.Snow,
                'f' => WeatherKind.Fog,
                _ => WeatherKind.Clear,
            };
            return new PictureHour(start.AddHours(i), Degrees(temp, fahrenheit), kind, c is 'R' or 't', d.Windy && i < 7, light, light == Daylight.Night);
        }).ToList();
        return new WeatherPicture("ok", hours, 0.35, Waxing: true, Preview: true);
    }
}
