using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Backdrop.Host;

/// <summary>Night = the date of the evening it starts; "after midnight" belongs to the same night.</summary>
internal sealed record SkyEvent(DateOnly Night, string Name, string Detail);

/// <summary>
/// The year's meteor showers and other sky events (sky-events.json, embedded; to be renewed once a
/// year). Only events visible from Texas are listed, with nights in US Central time. Sources: International Meteor
/// Organization calendars 2026/2027 (peaks and hourly rates under a perfect sky), US Naval Observatory
/// (full moons) and JPL Horizons (planets, moon).
/// </summary>
internal static class SkyEvents
{
    private const int DaysAhead = 7;
    public const int NightEndsHour = 7; // at 2 AM it is still last evening's night

    public static IReadOnlyList<SkyEvent> All { get; } = Load();

    public static DateOnly NightOf(DateTime now) => DateOnly.FromDateTime(now.AddHours(-NightEndsHour));

    /// <summary>Events from a week ahead until their night is over, soonest first.</summary>
    public static IReadOnlyList<(SkyEvent Event, int DaysLeft)> Upcoming(DateTime now) => Upcoming(All, NightOf(now));

    public static IReadOnlyList<(SkyEvent Event, int DaysLeft)> Upcoming(IEnumerable<SkyEvent> events, DateOnly tonight) =>
        events.Select(e => (Event: e, DaysLeft: e.Night.DayNumber - tonight.DayNumber))
            .Where(e => e.DaysLeft is >= 0 and <= DaysAhead).OrderBy(e => e.DaysLeft).ToList();

    /// <summary>The whole list is in the past: time to add another year.</summary>
    public static bool RanOut(DateTime now) => All.All(e => e.Night < NightOf(now));

    private static List<SkyEvent> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("sky-events.json")
            ?? throw new InvalidOperationException("sky-events.json is not embedded");
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.EnumerateArray().Select(e => new SkyEvent(
            DateOnly.ParseExact(e.GetProperty("night").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            e.GetProperty("name").GetString()!, e.GetProperty("detail").GetString()!)).ToList();
    }
}
