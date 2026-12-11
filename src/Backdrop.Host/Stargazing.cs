using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Backdrop.Host;

/// <summary>A place to look at the stars. Darkness is the zenith sky brightness in mag/arcsec² (higher =
/// darker: a big city ~18, a pristine desert 22). Closes: day visitors must be out by then; null = no
/// closing time.</summary>
internal sealed record StarSpot(string Id, string Name, double Lat, double Lon, double Darkness, TimeSpan? Closes = null);

/// <summary>A spot with its one-way drive. Estimated = straight-line guess, no routing answer yet.</summary>
internal sealed record Reachable(StarSpot Spot, int DriveMinutes, bool Estimated);

/// <summary>One forecast hour. Null = the service had no value; never treated as good.</summary>
internal sealed record SkyHour(DateTimeOffset At, double? Cloud, double? VisibilityMetres, double? WindKmh, double? RainMm);

/// <summary>Everything that keeps a moment from being good. Order = order of mention.</summary>
internal enum Issue
{
    NoForecast,
    Closed,
    HomeLate,
    Rain,
    Cloud,
    Haze,
    Moon,
    Wind,
    Daylight,
}

/// <summary>One possible trip: leave, gaze for 30 minutes, drive home.</summary>
internal sealed record Trip(
    Reachable To, DateTimeOffset Leave, DateTimeOffset Arrive, DateTimeOffset LeaveSpot, DateTimeOffset Home,
    double? Cloud, double MoonLit, bool MoonUp, DateTimeOffset? MoonSets, IReadOnlyList<Issue> Issues)
{
    public bool Good => Issues.Count == 0;
}

/// <summary>
/// The stargazing rules as plain functions: no UI, no network, no clock (the caller passes "now"), so
/// they can be tested for any night.
/// </summary>
internal static class Stargazing
{
    public const int GazeMinutes = 30;
    public const double MinDarkness = 20.7;          // brighter spots are never suggested

    // Fine steps: in June the time between "dark on arrival" and "home by 00:15" is only minutes long.
    private const int DepartureStep = 5;

    private const double MaxCloud = 25;              // %
    private const double MaxMoonLit = 0.25;          // a thin crescent doesn't hurt
    private const double MinVisibility = 10_000;     // metres; below = haze or fog
    private const double MaxWind = 40;               // km/h
    private const double FullDarkness = -18;         // sun altitude: end of astronomical twilight
    private const double ClearlyDarker = 0.3;        // mag/arcsec²…
    private const int WorthExtraMinutes = 20;        // …is worth this much more driving each way

    /// <summary>The last departure suggested ahead of time (later ones only if it is already later).</summary>
    private static readonly TimeSpan s_lastDeparture = new(22, 0, 0);

    /// <summary>Back home by 00:15 the night we set out, whatever the spot. Trips that take longer drop
    /// out, so the choice falls to the next nearest spot that makes it.</summary>
    public static DateTimeOffset HomeBy(DateTimeOffset leave) =>
        new DateTimeOffset(leave.Date, leave.Offset).AddDays(1).AddMinutes(15);

    /// <summary>The public spots shipped with the app (stargazing-spots.json, embedded).</summary>
    public static IReadOnlyList<StarSpot> PublicSpots { get; } = LoadPublicSpots();

    /// <summary>Friday and Saturday nights may allow a longer drive than nights before a workday.</summary>
    public static bool IsWeekend(DateTimeOffset evening) => evening.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;

    /// <summary>Straight line × a typical road detour at a typical rural average speed.</summary>
    public static int EstimateDrive(double lat1, double lon1, double lat2, double lon2)
    {
        const double rad = Math.PI / 180, detour = 1.28, kmPerMinute = 80 / 60.0;
        double a = Math.Pow(Math.Sin((lat2 - lat1) * rad / 2), 2)
            + Math.Cos(lat1 * rad) * Math.Cos(lat2 * rad) * Math.Pow(Math.Sin((lon2 - lon1) * rad / 2), 2);
        double km = 2 * 6371 * Math.Asin(Math.Sqrt(a));
        return (int)Math.Round(km * detour / kmPerMinute);
    }

    /// <summary>
    /// The trip to suggest: the earliest departure from now on (then every 5 minutes up to 22:00) with
    /// a good spot. If there is none, the closest miss, whose Issues say why. Null = nowhere to go.
    /// </summary>
    public static Trip? Best(IReadOnlyList<Reachable> spots, IReadOnlyDictionary<string, IReadOnlyList<SkyHour>> forecasts,
        DateTimeOffset now, int maxDrive)
    {
        var candidates = spots.Where(s => s.DriveMinutes <= maxDrive && s.Spot.Darkness >= MinDarkness)
            .OrderBy(s => s.DriveMinutes).ToList();
        Trip? nearMiss = null;
        foreach (var leave in Departures(now))
        {
            var trips = candidates
                .Select(s => Check(s, forecasts.TryGetValue(s.Spot.Id, out var f) ? f : [], leave)).ToList();
            var good = trips.Where(t => t.Good).ToList();
            if (good.Count > 0)
            {
                return Pick(good);
            }

            foreach (var t in trips)
            {
                // Fewest problems, then least cloud; on a tie the earlier and nearer one stays.
                if (nearMiss is null || t.Issues.Count < nearMiss.Issues.Count
                    || (t.Issues.Count == nearMiss.Issues.Count && (t.Cloud ?? 101) < (nearMiss.Cloud ?? 101)))
                {
                    nearMiss = t;
                }
            }
        }

        return nearMiss;
    }

    private static IEnumerable<DateTimeOffset> Departures(DateTimeOffset now)
    {
        yield return now;
        var day = new DateTimeOffset(now.Date, now.Offset);
        for (var t = TimeSpan.FromMinutes((Math.Floor(now.TimeOfDay.TotalMinutes / DepartureStep) + 1) * DepartureStep); t <= s_lastDeparture;
             t += TimeSpan.FromMinutes(DepartureStep))
        {
            yield return day + t;
        }
    }

    /// <summary>Nearest, unless a clearly darker one costs only a little more driving (the darkest of
    /// those). Trips arrive ordered by drive time.</summary>
    private static Trip Pick(IReadOnlyList<Trip> good)
    {
        var nearest = good[0].To;
        return good
            .Where(t => t.To.DriveMinutes <= nearest.DriveMinutes + WorthExtraMinutes
                && t.To.Spot.Darkness >= nearest.Spot.Darkness + ClearlyDarker - 1e-6)
            .OrderByDescending(t => t.To.Spot.Darkness).ThenBy(t => t.To.DriveMinutes)
            .FirstOrDefault() ?? good[0];
    }

    public static Trip Check(Reachable to, IReadOnlyList<SkyHour> forecast, DateTimeOffset leave)
    {
        var spot = to.Spot;
        var drive = TimeSpan.FromMinutes(to.DriveMinutes);
        var arrive = leave + drive;
        var leaveSpot = arrive + TimeSpan.FromMinutes(GazeMinutes);
        var issues = new List<Issue>();

        // Values are hourly: use every hour from the one before arrival to the one after leaving.
        var hours = forecast.Where(h => h.At > arrive.AddHours(-1) && h.At < leaveSpot.AddHours(1)).ToList();
        bool covered = hours.Any(h => h.At <= arrive) && hours.Any(h => h.At >= leaveSpot);
        double? cloud = covered && hours.All(h => h.Cloud is not null) ? hours.Max(h => h.Cloud) : null;
        if (cloud is null)
        {
            issues.Add(Issue.NoForecast);
        }
        else
        {
            if (hours.Any(h => h.RainMm > 0))
            {
                issues.Add(Issue.Rain);
            }

            if (cloud > MaxCloud)
            {
                issues.Add(Issue.Cloud);
            }

            if (hours.Any(h => h.VisibilityMetres < MinVisibility))
            {
                issues.Add(Issue.Haze);
            }

            if (hours.Any(h => h.WindKmh >= MaxWind))
            {
                issues.Add(Issue.Wind);
            }
        }

        // Closing time is on the evening we set out; a visit past midnight is after it as well.
        if (spot.Closes is { } closes && leaveSpot > new DateTimeOffset(leave.Date, leave.Offset) + closes)
        {
            issues.Add(Issue.Closed);
        }

        if (leaveSpot + drive > HomeBy(leave))
        {
            issues.Add(Issue.HomeLate);
        }

        if (SkyMath.SunAltitude(arrive, spot.Lat, spot.Lon) > FullDarkness)
        {
            issues.Add(Issue.Daylight);
        }

        double lit = SkyMath.MoonIllumination(arrive);
        bool moonUp = IsMoonUp(arrive, spot) || IsMoonUp(leaveSpot, spot);
        if (moonUp && lit > MaxMoonLit)
        {
            issues.Add(Issue.Moon);
        }

        issues.Sort();
        return new Trip(to, leave, arrive, leaveSpot, leaveSpot + drive, cloud, lit, moonUp,
            moonUp ? NextMoonset(leaveSpot, spot) : null, issues);
    }

    // -0.8°: refraction lifts the moon's rim into view until its centre is this far below the horizon.
    private static bool IsMoonUp(DateTimeOffset at, StarSpot spot) => SkyMath.MoonAltitude(at, spot.Lat, spot.Lon) > -0.8;

    /// <summary>When the moon goes down after <paramref name="from"/>, or null if not before morning.</summary>
    private static DateTimeOffset? NextMoonset(DateTimeOffset from, StarSpot spot)
    {
        for (int minutes = 0; minutes <= 6 * 60; minutes += 5)
        {
            if (!IsMoonUp(from.AddMinutes(minutes), spot))
            {
                return from.AddMinutes(minutes);
            }
        }

        return null;
    }

    private static List<StarSpot> LoadPublicSpots()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("stargazing-spots.json")
            ?? throw new InvalidOperationException("stargazing-spots.json is not embedded");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.EnumerateArray().Select(e => new StarSpot(
            e.GetProperty("id").GetString()!, e.GetProperty("name").GetString()!,
            e.GetProperty("lat").GetDouble(), e.GetProperty("lon").GetDouble(), e.GetProperty("darkness").GetDouble(),
            e.TryGetProperty("closes", out var c)
                ? TimeSpan.ParseExact(c.GetString()!, @"hh\:mm", CultureInfo.InvariantCulture) : null)).ToList();
    }
}
