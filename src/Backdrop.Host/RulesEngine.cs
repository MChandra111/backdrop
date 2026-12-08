using System.Globalization;

namespace Backdrop.Host;

internal enum RuleKind
{
    /// <summary>Allowed for DailyMinutes of foreground time per calendar day.</summary>
    Limit,

    /// <summary>Blocked between Start and End on the chosen Days (End ≤ Start crosses midnight).</summary>
    Schedule,

    /// <summary>Always blocked.</summary>
    Block,
}

/// <summary>One usage rule from config.json "rules".</summary>
internal sealed class UsageRule
{
    /// <summary>Lower-case exe file name, e.g. "steam.exe".</summary>
    public string Exe { get; set; } = "";

    public RuleKind Kind { get; set; } = RuleKind.Limit;

    public bool Enabled { get; set; } = true;

    public int DailyMinutes { get; set; } = 60;

    public List<DayOfWeek> Days { get; set; } = [.. Enum.GetValues<DayOfWeek>()];

    /// <summary>"HH:mm" local time.</summary>
    public string Start { get; set; } = "09:00";

    /// <summary>"HH:mm" local time.</summary>
    public string End { get; set; } = "17:00";

    public UsageRule Clone() => new()
    {
        Exe = Exe, Kind = Kind, Enabled = Enabled, DailyMinutes = DailyMinutes,
        Days = [.. Days], Start = Start, End = End,
    };

    /// <summary>Short human description ("60 min/day", "Mon–Fri 09:00–17:00", "always").</summary>
    public string Describe() => Kind switch
    {
        RuleKind.Limit => $"{DailyMinutes} min per day",
        RuleKind.Schedule => $"{DescribeDays(Days)} {Start}–{End}",
        _ => "always",
    };

    public static string DescribeDays(IReadOnlyCollection<DayOfWeek> days)
    {
        if (days.Count == 7)
        {
            return "Every day";
        }

        var names = CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames;
        // Monday-first order reads more naturally than DayOfWeek's Sunday-first.
        return string.Join(" ", Enumerable.Range(1, 7).Select(i => (DayOfWeek)(i % 7)).Where(days.Contains).Select(d => names[(int)d]));
    }
}

/// <summary>What the rules say about one app right now.</summary>
/// <param name="Blocked">The app must not be used now.</param>
/// <param name="Reason">Why it is blocked (shown to the user).</param>
/// <param name="Remaining">Time left under the tightest daily limit, if any.</param>
/// <param name="RecheckAt">Next local time the verdict can change on its own (budget used up,
/// schedule window opens/closes); null = only on a new event.</param>
internal sealed record Verdict(bool Blocked, string Reason, TimeSpan? Remaining, DateTime? RecheckAt);

/// <summary>Pure rule evaluation: no Win32, no clock of its own — easy to reason about and test.</summary>
internal static class RulesEngine
{
    public static Verdict Evaluate(IEnumerable<UsageRule> rules, string exe, TimeSpan usedToday, DateTime now)
    {
        bool blocked = false;
        string reason = "";
        TimeSpan? remaining = null;
        DateTime? recheck = null;

        void Block(string why)
        {
            if (!blocked)
            {
                blocked = true;
                reason = why;
            }
        }

        void RecheckAt(DateTime at)
        {
            if (at > now && (recheck is null || at < recheck))
            {
                recheck = at;
            }
        }

        foreach (var rule in rules)
        {
            if (!rule.Enabled || !rule.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (rule.Kind)
            {
                case RuleKind.Block:
                    Block("Blocked at all times");
                    break;

                case RuleKind.Limit:
                {
                    var left = TimeSpan.FromMinutes(rule.DailyMinutes) - usedToday;
                    if (left <= TimeSpan.Zero)
                    {
                        Block($"Daily limit of {rule.DailyMinutes} min reached");
                        left = TimeSpan.Zero;
                    }
                    else
                    {
                        // Only valid while the app keeps running in the foreground; the caller
                        // re-evaluates on every foreground change anyway.
                        RecheckAt(now + left);
                    }

                    remaining = remaining is { } r && r < left ? r : left;
                    break;
                }

                case RuleKind.Schedule:
                {
                    if (!TryParse(rule.Start, out var start) || !TryParse(rule.End, out var end) || rule.Days.Count == 0)
                    {
                        break;
                    }

                    var (inWindow, windowEnd) = InWindow(rule, start, end, now);
                    if (inWindow)
                    {
                        Block($"Blocked {rule.Describe()}");
                        RecheckAt(windowEnd);
                    }
                    else if (NextStart(rule, start, now) is { } next)
                    {
                        RecheckAt(next);
                    }

                    break;
                }
            }
        }

        // Daily limits reset at midnight.
        RecheckAt(now.Date.AddDays(1));
        return new Verdict(blocked, reason, remaining, recheck);
    }

    public static bool TryParse(string hhmm, out TimeSpan time) =>
        TimeSpan.TryParseExact(hhmm, @"hh\:mm", CultureInfo.InvariantCulture, out time) && time < TimeSpan.FromDays(1);

    /// <summary>Is <paramref name="now"/> inside a window that started on one of the rule's days?</summary>
    private static (bool Inside, DateTime End) InWindow(UsageRule rule, TimeSpan start, TimeSpan end, DateTime now)
    {
        // Look at the window that started today and the one that started yesterday (a window like
        // 22:00–02:00 begins on Friday and covers Saturday's early hours).
        foreach (var day in new[] { now.Date, now.Date.AddDays(-1) })
        {
            if (!rule.Days.Contains(day.DayOfWeek))
            {
                continue;
            }

            var from = day + start;
            var to = end > start ? day + end : day.AddDays(1) + end;
            if (now >= from && now < to)
            {
                return (true, to);
            }
        }

        return (false, default);
    }

    private static DateTime? NextStart(UsageRule rule, TimeSpan start, DateTime now)
    {
        for (int d = 0; d <= 7; d++)
        {
            var candidate = now.Date.AddDays(d) + start;
            if (candidate > now && rule.Days.Contains(candidate.DayOfWeek))
            {
                return candidate;
            }
        }

        return null;
    }
}
