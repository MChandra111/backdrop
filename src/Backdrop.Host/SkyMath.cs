namespace Backdrop.Host;

/// <summary>
/// Where the sun and moon are, computed locally (no service needed). Standard low-precision series
/// (Meeus, "Astronomical Algorithms", ch. 25 and 47, largest terms only): the sun is good to about
/// 0.01° and the moon to about 0.1°, i.e. well under a minute or two in rise/set and twilight times.
/// </summary>
internal static class SkyMath
{
    private const double Rad = Math.PI / 180;

    /// <summary>Sun altitude in degrees above the horizon (geometric, no refraction).</summary>
    public static double SunAltitude(DateTimeOffset at, double lat, double lon)
    {
        double d = DaysSinceJ2000(at);
        return Altitude(d, SunLongitude(d), 0, lat, lon);
    }

    /// <summary>Moon altitude in degrees as seen from the ground.</summary>
    public static double MoonAltitude(DateTimeOffset at, double lat, double lon)
    {
        double d = DaysSinceJ2000(at);
        var (lambda, beta, km) = Moon(d);
        double altitude = Altitude(d, lambda, beta, lat, lon);
        // The series is for the Earth's centre. The moon is close enough that an observer on the
        // surface sees it up to ~1° lower (parallax), which moves moonset by several minutes.
        return altitude - Math.Asin(6378.14 / km) / Rad * Math.Cos(altitude * Rad);
    }

    /// <summary>Lit part of the moon's disc, 0 (new) to 1 (full).</summary>
    public static double MoonIllumination(DateTimeOffset at)
    {
        double d = DaysSinceJ2000(at);
        var (lambda, beta, _) = Moon(d);
        double cosElongation = Math.Cos(beta * Rad) * Math.Cos((lambda - SunLongitude(d)) * Rad);
        return (1 - cosElongation) / 2;
    }

    private static double DaysSinceJ2000(DateTimeOffset at) => at.ToUnixTimeMilliseconds() / 86_400_000.0 - 10957.5;

    private static double Sin(double degrees) => Math.Sin(degrees * Rad);

    private static double Cos(double degrees) => Math.Cos(degrees * Rad);

    private static double SunLongitude(double d)
    {
        double g = 357.529 + 0.98560028 * d;
        double q = 280.459 + 0.98564736 * d;
        return q + 1.915 * Sin(g) + 0.020 * Sin(2 * g);
    }

    /// <summary>Ecliptic longitude and latitude (degrees) and distance (km).</summary>
    private static (double Lambda, double Beta, double Km) Moon(double d)
    {
        double t = d / 36525;
        double l = 218.3164477 + 481267.88123421 * t; // mean longitude
        double e = 297.8501921 + 445267.1114034 * t;  // mean elongation from the sun
        double s = 357.5291092 + 35999.0502909 * t;   // sun's mean anomaly
        double m = 134.9633964 + 477198.8675055 * t;  // moon's mean anomaly
        double f = 93.2720950 + 483202.0175233 * t;   // argument of latitude

        double lambda = l
            + 6.288774 * Sin(m) + 1.274027 * Sin(2 * e - m) + 0.658314 * Sin(2 * e) + 0.213618 * Sin(2 * m)
            - 0.185116 * Sin(s) - 0.114332 * Sin(2 * f) + 0.058793 * Sin(2 * e - 2 * m)
            + 0.057066 * Sin(2 * e - s - m) + 0.053322 * Sin(2 * e + m) + 0.045758 * Sin(2 * e - s)
            - 0.040923 * Sin(s - m) - 0.034720 * Sin(e) - 0.030383 * Sin(s + m) + 0.015327 * Sin(2 * e - 2 * f);
        double beta = 5.128122 * Sin(f) + 0.280602 * Sin(m + f) + 0.277693 * Sin(m - f) + 0.173237 * Sin(2 * e - f)
            + 0.055413 * Sin(2 * e - m + f) + 0.046271 * Sin(2 * e - m - f) + 0.032573 * Sin(2 * e + f);
        double km = 385000.56 - 20905.355 * Cos(m) - 3699.111 * Cos(2 * e - m) - 2955.968 * Cos(2 * e) - 569.925 * Cos(2 * m);
        return (lambda, beta, km);
    }

    /// <summary>Ecliptic position → equatorial → altitude at a place (degrees).</summary>
    private static double Altitude(double d, double lambda, double beta, double lat, double lon)
    {
        double obliquity = 23.439 - 0.00000036 * d;
        double ra = Math.Atan2(Sin(lambda) * Cos(obliquity) - Math.Tan(beta * Rad) * Sin(obliquity), Cos(lambda)) / Rad;
        double sinDec = Sin(beta) * Cos(obliquity) + Cos(beta) * Sin(obliquity) * Sin(lambda);
        double dec = Math.Asin(sinDec) / Rad;
        double siderealTime = 280.46061837 + 360.98564736629 * d + lon;
        return Math.Asin(Sin(lat) * sinDec + Cos(lat) * Cos(dec) * Cos(siderealTime - ra)) / Rad;
    }
}
