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

internal sealed class AppConfig
{
    public int Version { get; set; } = 1;

    public MonitorSelection Monitors { get; set; } = new();

    /// <summary>Global hotkey that opens Settings, e.g. "Ctrl+Alt+B". Edited in JSON for now.</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+B";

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

            return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), s_json) ?? new AppConfig();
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
