using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Backdrop.Host;

/// <summary>One field of a widget's settings schema (manifest.json "settings").</summary>
internal sealed class WidgetSettingSpec
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>"string", "number" or "boolean".</summary>
    public string Type { get; set; } = "string";
    public JsonElement Default { get; set; }
    public string? Help { get; set; }
}

internal sealed class WidgetSize
{
    public int W { get; set; } = 2;
    public int H { get; set; } = 2;
}

/// <summary>src/widgets/&lt;id&gt;/manifest.json.</summary>
internal sealed class WidgetManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>ES module (relative to the widget folder) exporting mount(root, ctx).</summary>
    public string Entry { get; set; } = "widget.js";
    /// <summary>Optional stylesheet, loaded inside the widget's shadow root.</summary>
    public string? Style { get; set; }
    public WidgetSize DefaultSize { get; set; } = new();
    /// <summary>Shown on new monitors without a saved layout.</summary>
    public bool DefaultEnabled { get; set; }
    /// <summary>Where the page auto-places it: null = right of the first third (clear of desktop
    /// icons), "topLeft" = from the top-left corner.</summary>
    public string? Placement { get; set; }
    public List<WidgetSettingSpec> Settings { get; set; } = [];

    /// <summary>URL path of the entry module under the page's origin.</summary>
    [JsonIgnore] public string EntryUrl => $"/widgets/{Id}/{Entry}";
    [JsonIgnore] public string? StyleUrl => Style is null ? null : $"/widgets/{Id}/{Style}";
}

/// <summary>A widget placed on one monitor. Grid units; X/Y null = not placed yet (page auto-places).</summary>
internal sealed class WidgetPlacement
{
    public string InstanceId { get; set; } = "";
    public string WidgetId { get; set; } = "";
    public int? X { get; set; }
    public int? Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    /// <summary>Overrides of the manifest defaults (only keys present in the schema are used).</summary>
    public Dictionary<string, JsonElement> Settings { get; set; } = [];
}

internal sealed class MonitorLayout
{
    public List<WidgetPlacement> Widgets { get; set; } = [];

    /// <summary>Folder shortcuts shown by this monitor's "folders" widget (Settings → Folders).</summary>
    public List<FolderShortcut> Folders { get; set; } = [];
}

/// <summary>One folder tile. The page only ever sees Id and Name; the path stays in the host.</summary>
internal sealed class FolderShortcut
{
    public const int MaxPerMonitor = 24;
    public const int MaxNameLength = 40;

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";

    public static FolderShortcut Create(string path, string? name = null) => new()
    {
        Id = Guid.NewGuid().ToString("N")[..8],
        Path = path,
        Name = CleanName(name, path),
    };

    /// <summary>Trimmed, capped name; falls back to the folder's own name (or the drive, e.g. "D:\").</summary>
    public static string CleanName(string? name, string path)
    {
        string n = (name ?? "").Trim();
        if (n.Length == 0)
        {
            n = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
            n = n.Length > 0 ? n : path;
        }

        return n.Length > MaxNameLength ? n[..MaxNameLength] : n;
    }

    /// <summary>Hand-edited config can hold anything: drop empty paths and duplicate ids, cap the count.</summary>
    public static List<FolderShortcut> Normalize(List<FolderShortcut>? list)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<FolderShortcut>();
        foreach (var f in list ?? [])
        {
            if (f is null || string.IsNullOrWhiteSpace(f.Path) || result.Count >= MaxPerMonitor)
            {
                continue;
            }

            string id = string.IsNullOrWhiteSpace(f.Id) || !seen.Add(f.Id) ? Create(f.Path).Id : f.Id;
            seen.Add(id);
            result.Add(new FolderShortcut { Id = id, Path = f.Path.Trim(), Name = CleanName(f.Name, f.Path.Trim()) });
        }

        return result;
    }
}

/// <summary>
/// Widgets shipped next to the exe in wwwroot/widgets/&lt;id&gt;/ (copied from src/widgets by the build).
/// Loaded once at startup; invalid manifests are logged and skipped, never fatal.
/// </summary>
internal sealed class WidgetCatalog
{
    private static readonly Regex s_id = new("^[a-z0-9][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant);
    private static readonly Regex s_file = new(@"^[A-Za-z0-9_\-]+\.(js|mjs|css)$", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, WidgetManifest> _byId;

    private WidgetCatalog(Dictionary<string, WidgetManifest> byId) => _byId = byId;

    public IReadOnlyCollection<WidgetManifest> All => _byId.Values;

    public WidgetManifest? Find(string id) => _byId.GetValueOrDefault(id);

    public static WidgetCatalog Load()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "wwwroot", "widgets");
        var found = new Dictionary<string, WidgetManifest>(StringComparer.Ordinal);
        if (!Directory.Exists(root))
        {
            Log.Error($"No widgets folder at {root}.");
            return new WidgetCatalog(found);
        }

        foreach (string dir in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            string path = Path.Combine(dir, "manifest.json");
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var m = JsonSerializer.Deserialize<WidgetManifest>(File.ReadAllText(path), s_json);
                string? problem = m is null ? "empty" : Validate(m, dir);
                if (problem is not null)
                {
                    Log.Error($"Widget {Path.GetFileName(dir)} skipped: {problem}.");
                    continue;
                }

                found[m!.Id] = m;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Log.Error($"Widget manifest {path} unreadable", ex);
            }
        }

        Log.Info($"Widgets loaded: {string.Join(", ", found.Keys)}.");
        return new WidgetCatalog(found);
    }

    /// <summary>Layout used for a monitor that has none saved yet: the default-enabled widgets, unplaced.</summary>
    public MonitorLayout DefaultLayout() => new()
    {
        Widgets = All.Where(m => m.DefaultEnabled).Select(NewPlacement).ToList(),
    };

    public static WidgetPlacement NewPlacement(WidgetManifest m) => new()
    {
        InstanceId = $"{m.Id}-{Guid.NewGuid():N}"[..(m.Id.Length + 9)],
        WidgetId = m.Id,
        W = m.DefaultSize.W,
        H = m.DefaultSize.H,
    };

    /// <summary>Manifest defaults overlaid with the placement's saved values (schema keys only).</summary>
    public static Dictionary<string, JsonElement> EffectiveSettings(WidgetManifest m, WidgetPlacement p)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var spec in m.Settings)
        {
            result[spec.Key] = p.Settings.TryGetValue(spec.Key, out var v) && v.ValueKind != JsonValueKind.Undefined
                ? v
                : spec.Default;
        }

        return result;
    }

    private static string? Validate(WidgetManifest m, string dir)
    {
        if (!s_id.IsMatch(m.Id))
        {
            return $"invalid id '{m.Id}' (lowercase letters, digits, '-')";
        }

        if (!string.Equals(m.Id, Path.GetFileName(dir), StringComparison.Ordinal))
        {
            return $"id '{m.Id}' must match its folder name";
        }

        // File names only (no paths): a manifest can't point outside its own folder.
        if (!s_file.IsMatch(m.Entry) || !File.Exists(Path.Combine(dir, m.Entry)))
        {
            return $"entry '{m.Entry}' missing or not a plain .js file name";
        }

        if (m.Style is not null && (!s_file.IsMatch(m.Style) || !File.Exists(Path.Combine(dir, m.Style))))
        {
            return $"style '{m.Style}' missing or not a plain .css file name";
        }

        if (m.DefaultSize.W is < 1 or > 24 || m.DefaultSize.H is < 1 or > 24)
        {
            return "defaultSize out of range (1–24 cells)";
        }

        foreach (var s in m.Settings)
        {
            if (string.IsNullOrWhiteSpace(s.Key) || s.Type is not ("string" or "number" or "boolean"))
            {
                return $"setting '{s.Key}' has an unsupported type '{s.Type}'";
            }
        }

        if (string.IsNullOrWhiteSpace(m.Name))
        {
            m.Name = m.Id;
        }

        return null;
    }
}
