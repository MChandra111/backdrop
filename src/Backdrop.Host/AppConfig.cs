using System.Text.Json;
using System.Text.Json.Serialization;

namespace Backdrop.Host;

internal enum MonitorMode
{
    All,
    Selected,
}

internal sealed class MonitorSelection
{
    public MonitorMode Mode { get; set; } = MonitorMode.All;

    /// <summary>Stable monitor ids (MonitorInfo.Id). Kept even while a monitor is unplugged,
    /// so plugging it back in restores its wallpaper.</summary>
    public List<string> Selected { get; set; } = [];
}

/// <summary>Break nudge (BreakNudge.cs), edited in Settings → Breaks.</summary>
internal sealed class BreakSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>First nudge after this many minutes at the screen without a break.</summary>
    public int AfterMinutes { get; set; } = 90;

    /// <summary>Then one more every this many minutes while the stretch goes on.</summary>
    public int RepeatMinutes { get; set; } = 30;

    /// <summary>An absence (locked, asleep, no input) at least this long counts as a break.</summary>
    public int AwayMinutes { get; set; } = 5;

    /// <summary>Hand-edited JSON can hold anything; keep every value in a sane range.</summary>
    public BreakSettings Normalized() => new()
    {
        Enabled = Enabled,
        AfterMinutes = Math.Clamp(AfterMinutes, 1, 480),
        RepeatMinutes = Math.Clamp(RepeatMinutes, 1, 240),
        AwayMinutes = Math.Clamp(AwayMinutes, 1, 60),
    };
}

/// <summary>Colour mood of the wallpaper and the app's windows (Phase 7c).</summary>
internal enum Mood
{
    Auto,
    Sunroom,
    Dusk,
}

/// <summary>How much the wallpaper moves. Still = nothing animates (cheapest).</summary>
internal enum Motion
{
    Still,
    Gentle,
    Lively,
}

/// <summary>Look settings (Settings → Look). Day/dusk times are JSON-only for now.</summary>
internal sealed class AppearanceSettings
{
    public Mood Mood { get; set; } = Mood.Auto;

    public Motion Motion { get; set; } = Motion.Gentle;

    /// <summary>Short UI sounds in the wallpaper (the Kanban "done" chime).</summary>
    public bool Sounds { get; set; } = true;

    /// <summary>Sound volume 0–100.</summary>
    public int Volume { get; set; } = 60;

    /// <summary>Auto mood: Sunroom from this time of day ("HH:mm")…</summary>
    public string DayStarts { get; set; } = "07:00";

    /// <summary>…until this one, then Dusk.</summary>
    public string DuskStarts { get; set; } = "19:00";

    public AppearanceSettings Normalized() => new()
    {
        Mood = Enum.IsDefined(Mood) ? Mood : Mood.Auto,
        Motion = Enum.IsDefined(Motion) ? Motion : Motion.Gentle,
        Sounds = Sounds,
        Volume = Math.Clamp(Volume, 0, 100),
        DayStarts = ParseTime(DayStarts, new TimeSpan(7, 0, 0)).ToString(@"hh\:mm"),
        DuskStarts = ParseTime(DuskStarts, new TimeSpan(19, 0, 0)).ToString(@"hh\:mm"),
    };

    public TimeSpan DayStartTime => ParseTime(DayStarts, new TimeSpan(7, 0, 0));

    public TimeSpan DuskStartTime => ParseTime(DuskStarts, new TimeSpan(19, 0, 0));

    private static TimeSpan ParseTime(string? text, TimeSpan fallback) =>
        TimeSpan.TryParseExact(text, @"h\:mm", null, out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1) ? t : fallback;
}

internal sealed class AppConfig
{
    public int Version { get; set; } = 1;

    public MonitorSelection Monitors { get; set; } = new();

    /// <summary>Global hotkey that opens Settings, e.g. "Ctrl+Alt+B". Edited in JSON for now.</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+B";

    /// <summary>Widget layout per monitor id (MonitorInfo.Id). Missing = not customised yet
    /// (the catalog's default layout is used and saved on the first change).</summary>
    public Dictionary<string, MonitorLayout> Layouts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per-app usage rules (Phase 5), edited in Settings → Usage limits.</summary>
    public List<UsageRule> Rules { get; set; } = [];

    /// <summary>"Take a break" nudges after long stretches at the screen.</summary>
    public BreakSettings Breaks { get; set; } = new();

    /// <summary>Mood and motion level of the wallpaper and windows.</summary>
    public AppearanceSettings Appearance { get; set; } = new();

    /// <summary>The fixed folder tiles: slot N is widget folder-N (Settings → Folders). Same on every
    /// monitor; which monitors show them is the usual per-monitor widget choice.</summary>
    public List<FolderSlot> Folders { get; set; } = FolderSlot.Normalize(null);

    /// <summary>Stargazing (Sky widget): home, drive limits, own spots. Personal, so only ever here.</summary>
    public StargazingSettings Stargazing { get; set; } = new();

    /// <summary>Saved layout for a monitor, or null.</summary>
    public MonitorLayout? FindLayout(string monitorId) =>
        Layouts.FirstOrDefault(kv => string.Equals(kv.Key, monitorId, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Saved layout, creating (and storing) the default one if the monitor has none yet.</summary>
    public MonitorLayout LayoutFor(string monitorId, WidgetCatalog catalog)
    {
        var layout = FindLayout(monitorId);
        if (layout is null)
        {
            layout = catalog.DefaultLayout();
            Layouts[monitorId] = layout;
        }

        return layout;
    }

    public bool IsMonitorEnabled(MonitorInfo m) =>
        Monitors.Mode == MonitorMode.All || Monitors.Selected.Contains(m.Id, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Loads/saves %APPDATA%\Backdrop\config.json. Never throws to callers.</summary>
internal static class ConfigStore
{
    private static readonly string s_dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Backdrop");

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string FilePath => Path.Combine(s_dir, "config.json");

    public static AppConfig Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppConfig();
            }

            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), s_json) ?? new AppConfig();
            // The deserializer builds a plain (case-sensitive) dictionary; monitor ids are compared
            // case-insensitively everywhere else.
            config.Layouts = new Dictionary<string, MonitorLayout>(config.Layouts ?? [], StringComparer.OrdinalIgnoreCase);
            config.Folders = FolderSlot.Normalize(config.Folders);
            config.Rules ??= [];
            config.Breaks = (config.Breaks ?? new BreakSettings()).Normalized();
            config.Appearance = (config.Appearance ?? new AppearanceSettings()).Normalized();
            config.Stargazing = (config.Stargazing ?? new StargazingSettings()).Normalized();
            return config;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"config.json unreadable; using defaults and keeping a copy as config.json.bad", ex);
            TryMove(FilePath, FilePath + ".bad");
            return new AppConfig();
        }
    }

    public static bool Save(AppConfig config)
    {
        try
        {
            Directory.CreateDirectory(s_dir);
            // Write a temp file then rename over the real one: a crash mid-write leaves the old
            // config intact instead of a truncated file.
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(config, s_json));
            File.Move(tmp, FilePath, overwrite: true);
            Log.Info($"Config saved: mode={config.Monitors.Mode}, selected={config.Monitors.Selected.Count}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Saving config.json failed", ex);
            return false;
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
