using System.Globalization;

namespace Backdrop.Host;

/// <summary>A spot the user added (Settings → Sky). Lives in config.json only.</summary>
internal sealed class OwnSpot
{
    public const int MaxNameLength = 40;

    public string Name { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Darkness { get; set; } = 21;
}

/// <summary>
/// Stargazing settings; home also places the weather forecast. Everything personal (home, own spots, drive times) stays in config.json: it must
/// never reach the repo, the log or the page (which only gets the chosen spot and its times).
/// </summary>
internal sealed class StargazingSettings
{
    public const int MaxOwnSpots = 4;
    public const int Unreachable = 5999; // minutes: beyond any drive limit
    private const int HomeDecimals = 2; // about 1 km: plenty for drive times and weather, vaguer than an address

    public double? HomeLat { get; set; }
    public double? HomeLon { get; set; }
    public int WeeknightMaxMinutes { get; set; } = 90;
    public int WeekendMaxMinutes { get; set; } = 120;
    public List<OwnSpot> OwnSpots { get; set; } = [];

    /// <summary>One-way minutes from home by <see cref="DriveKey"/>, from the one-off route lookup.</summary>
    public Dictionary<string, int> DriveMinutes { get; set; } = [];

    public bool HasHome => HomeLat is not null && HomeLon is not null;

    /// <summary>By position, so a moved spot is looked up again and a renamed one isn't.</summary>
    public static string DriveKey(StarSpot s) => FormatPoint(s.Lat, s.Lon, 4);

    public IReadOnlyList<StarSpot> AllSpots() =>
        [.. Stargazing.PublicSpots, .. OwnSpots.Select((s, i) => new StarSpot($"own-{i + 1}", s.Name, s.Lat, s.Lon, s.Darkness))];

    /// <summary>Hand-edited JSON can hold anything; also where home gets rounded.</summary>
    public StargazingSettings Normalized()
    {
        bool home = HomeLat is { } la && HomeLon is { } lo && IsPoint(la, lo);
        var result = new StargazingSettings
        {
            HomeLat = home ? Math.Round(HomeLat!.Value, HomeDecimals) : null,
            HomeLon = home ? Math.Round(HomeLon!.Value, HomeDecimals) : null,
            WeeknightMaxMinutes = Math.Clamp(WeeknightMaxMinutes, 10, 300),
            WeekendMaxMinutes = Math.Clamp(WeekendMaxMinutes, 10, 300),
            OwnSpots = (OwnSpots ?? []).Where(s => s is not null && IsPoint(s.Lat, s.Lon)).Take(MaxOwnSpots).Select(s => new OwnSpot
            {
                Name = Clean(s.Name),
                Lat = Math.Round(s.Lat, 4),
                Lon = Math.Round(s.Lon, 4),
                Darkness = double.IsFinite(s.Darkness) ? Math.Clamp(Math.Round(s.Darkness, 1), 17, 22) : 21,
            }).ToList(),
        };
        if (home)
        {
            // Forget drive times of spots that are gone, so the list doesn't grow with every edit.
            var keys = result.AllSpots().Select(DriveKey).ToHashSet();
            result.DriveMinutes = (DriveMinutes ?? []).Where(d => keys.Contains(d.Key) && d.Value is > 0 and <= Unreachable)
                .ToDictionary(d => d.Key, d => d.Value);
        }

        return result;
    }

    /// <summary>"33.1, -97.5" (what right-click → copy gives in Google Maps) → a point.</summary>
    public static bool TryParsePoint(string text, out double lat, out double lon)
    {
        lat = lon = 0;
        var parts = text.Trim().Trim('(', ')').Split(',');
        return parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out lat)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out lon)
            && IsPoint(lat, lon);
    }

    public static string FormatPoint(double lat, double lon, int decimals) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(lat, decimals)}, {Math.Round(lon, decimals)}");

    private static bool IsPoint(double lat, double lon) => lat is >= -90 and <= 90 && lon is >= -180 and <= 180;

    private static string Clean(string? name)
    {
        string n = (name ?? "").Trim();
        return n.Length == 0 ? "My spot" : n.Length > OwnSpot.MaxNameLength ? n[..OwnSpot.MaxNameLength] : n;
    }
}
