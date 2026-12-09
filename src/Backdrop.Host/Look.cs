using Microsoft.Win32;

namespace Backdrop.Host;

/// <summary>
/// Resolves the configured mood (Auto / Sunroom / Dusk) to the one in effect now and tells
/// listeners when it changes. Auto switches at the day/dusk times from config: one one-shot timer
/// armed for the next boundary (no polling). A WinForms timer counts elapsed time, which drifts
/// across sleep or a clock change, so those events re-resolve and re-arm it.
/// </summary>
internal sealed class Look : IDisposable
{
    private readonly System.Windows.Forms.Timer _timer = new();
    private AppearanceSettings _settings;

    public Look(AppearanceSettings settings)
    {
        _settings = settings;
        _timer.Tick += (_, _) => Resolve("scheduled");
        // SystemEvents raise on a dedicated thread unless created on a thread with a message loop;
        // ours is the UI thread (constructed from BackdropContext), so handlers run there.
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Resolve("start", notify: false);
    }

    /// <summary>The mood in effect now: never Auto.</summary>
    public Mood Mood { get; private set; } = Mood.Sunroom;

    public Motion Motion => _settings.Motion;

    /// <summary>Raised when the effective mood or the motion level changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The page message carrying the look ("look": mood + motion, lower case).</summary>
    public object Message => new
    {
        type = "look",
        mood = Mood == Mood.Dusk ? "dusk" : "sunroom",
        motion = Motion.ToString().ToLowerInvariant(),
        sounds = _settings.Sounds,
        volume = _settings.Volume,
    };

    public void Reconfigure(AppearanceSettings settings)
    {
        // Sounds ride on the "look" message too, so a change there must re-send it like motion.
        bool motionChanged = settings.Motion != _settings.Motion
            || settings.Sounds != _settings.Sounds || settings.Volume != _settings.Volume;
        _settings = settings;
        if (!Resolve("settings") && motionChanged)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Re-computes the mood and re-arms the timer; returns true if it raised Changed.</summary>
    private bool Resolve(string reason, bool notify = true)
    {
        _timer.Stop();
        var now = DateTime.Now;
        var mood = _settings.Mood;
        string next = "";
        if (mood == Mood.Auto)
        {
            var (resolved, at) = AutoMood(now, _settings.DayStartTime, _settings.DuskStartTime);
            mood = resolved;
            // +1 s so the tick lands just past the boundary, not a hair before it.
            _timer.Interval = (int)Math.Clamp((at - now).TotalMilliseconds + 1000, 1000, int.MaxValue);
            _timer.Start();
            next = $", auto, next switch {at:HH:mm}";
        }

        bool changed = mood != Mood;
        Mood = mood;
        Log.Info($"Look: mood={Mood}, motion={Motion} ({reason}{next}).");
        if (changed && notify)
        {
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return false;
    }

    /// <summary>Sunroom between day and dusk start, else Dusk; plus when that next flips.</summary>
    internal static (Mood Mood, DateTime NextSwitch) AutoMood(DateTime now, TimeSpan day, TimeSpan dusk)
    {
        if (day == dusk)
        {
            return (Mood.Sunroom, now.Date.AddDays(1) + day); // degenerate config: always day
        }

        var t = now.TimeOfDay;
        // Handles both day < dusk (usual) and a window that wraps midnight.
        bool isDay = day < dusk ? t >= day && t < dusk : t >= day || t < dusk;
        var boundary = isDay ? dusk : day;
        var next = now.Date + boundary;
        if (next <= now)
        {
            next = next.AddDays(1);
        }

        return (isDay ? Mood.Sunroom : Mood.Dusk, next);
    }

    private void OnTimeChanged(object? sender, EventArgs e) => Resolve("clock changed");

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Resolve("resume");
        }
    }

    public void Dispose()
    {
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer.Dispose();
    }
}
