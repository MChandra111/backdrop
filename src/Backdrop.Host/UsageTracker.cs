using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Backdrop.Host;

/// <summary>
/// Turns foreground changes into usage segments. Exactly one segment is open while an app is in
/// the foreground and the user is actually there: not while the session is locked, the machine is
/// asleep, or there has been no input for <see cref="IdleThreshold"/> (unless the app is in true,
/// borderless fullscreen — a video or game without input is still being used).
/// </summary>
internal sealed class UsageTracker : IDisposable
{
    public static readonly TimeSpan IdleThreshold = TimeSpan.FromMinutes(5);

    // While idle there is no event for "input arrived" short of a global keyboard+mouse hook, which
    // would cost far more than this check. This timer runs ONLY while the user is idle.
    private static readonly TimeSpan IdleRecheck = TimeSpan.FromSeconds(10);

    private readonly UsageStore _store;
    private readonly Func<bool> _foregroundIsFullscreen;
    private readonly System.Windows.Forms.Timer _idleTimer = new();
    private AppInfo? _foreground;   // app in front (null = desktop, our own windows, unknown)
    private AppInfo? _open;         // app of the open segment
    private DateTimeOffset _openSince;
    private bool _locked;
    private bool _suspended;
    private bool _idle;

    public UsageTracker(UsageStore store, Func<bool> foregroundIsFullscreen)
    {
        _store = store;
        _foregroundIsFullscreen = foregroundIsFullscreen;
        _idleTimer.Tick += (_, _) => OnIdleTimer();
    }

    /// <summary>The app currently being counted (null when nothing is).</summary>
    public AppInfo? Current => _open;

    /// <summary>Raised when <see cref="Current"/> changes (after the old segment is stored).</summary>
    public event EventHandler? CurrentChanged;

    /// <summary>The user isn't at the PC: session locked, machine asleep, or idle (see class summary).</summary>
    public bool Away => _locked || _suspended || _idle;

    /// <summary>Raised when <see cref="Away"/> flips. The argument is when it really happened: for
    /// idle that is the last (or first new) input, not the moment we noticed.</summary>
    public event EventHandler<DateTimeOffset>? AwayChanged;

    public void SetForeground(AppInfo? app)
    {
        _foreground = app;
        Refresh(DateTimeOffset.UtcNow);
    }

    public void SetLocked(bool locked)
    {
        bool wasAway = Away;
        _locked = locked;
        Refresh(DateTimeOffset.UtcNow);
        RaiseAway(wasAway, DateTimeOffset.UtcNow);
    }

    public void SetSuspended(bool suspended)
    {
        bool wasAway = Away;
        _suspended = suspended;
        Refresh(DateTimeOffset.UtcNow);
        RaiseAway(wasAway, DateTimeOffset.UtcNow);
    }

    private void RaiseAway(bool wasAway, DateTimeOffset at)
    {
        if (Away != wasAway)
        {
            AwayChanged?.Invoke(this, at);
        }
    }

    /// <summary>Today's (local calendar day) per-app totals including the open segment, largest first.</summary>
    public List<AppUsage> TodayTotals()
    {
        var now = DateTimeOffset.Now;
        var midnight = new DateTimeOffset(now.Date, now.Offset);
        var totals = _store.Totals(midnight, now).ToDictionary(u => u.Exe, StringComparer.OrdinalIgnoreCase);
        if (_open is { } app)
        {
            double open = (now - Max(_openSince, midnight)).TotalSeconds;
            totals[app.Exe] = totals.TryGetValue(app.Exe, out var u)
                ? u with { Seconds = u.Seconds + open }
                : new AppUsage(app.Exe, app.DisplayName, open);
        }

        return totals.Values.OrderByDescending(u => u.Seconds).ToList();
    }

    /// <summary>Foreground time of one app today, including the open segment.</summary>
    public TimeSpan UsedToday(string exe) =>
        TimeSpan.FromSeconds(TodayTotals().FirstOrDefault(u => u.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))?.Seconds ?? 0);

    /// <summary>Stores the open segment (call on Quit).</summary>
    public void Dispose()
    {
        _idleTimer.Dispose();
        Close(DateTimeOffset.UtcNow);
    }

    /// <summary>Brings the open segment in line with the current conditions.</summary>
    private void Refresh(DateTimeOffset now)
    {
        AppInfo? wanted = _locked || _suspended || _idle ? null : _foreground;
        if (wanted?.Exe == _open?.Exe && wanted?.ProcessId == _open?.ProcessId)
        {
            return;
        }

        Close(now);
        if (wanted is not null)
        {
            _open = wanted;
            _openSince = now;
        }

        ArmIdleTimer();
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Close(DateTimeOffset end)
    {
        if (_open is not { } app)
        {
            return;
        }

        var length = end - _openSince;
        // Sub-second segments are Alt-Tab flicker, not usage.
        if (length >= TimeSpan.FromSeconds(1))
        {
            _store.AddSegment(app, _openSince, end);
            Log.Info($"Usage: {app.Exe} {length.TotalSeconds:0}s.");
        }

        _open = null;
    }

    /// <summary>One-shot timer at the moment the user would become idle (re-armed on each tick):
    /// while someone is typing it fires at most every 5 minutes.</summary>
    private void ArmIdleTimer()
    {
        _idleTimer.Stop();
        if (_idle)
        {
            Start(IdleRecheck);
        }
        else if (_open is not null)
        {
            Start(IdleThreshold - IdleFor());
        }
    }

    private void Start(TimeSpan due)
    {
        _idleTimer.Interval = (int)Math.Clamp(due.TotalMilliseconds, 1000, int.MaxValue);
        _idleTimer.Start();
    }

    private void OnIdleTimer()
    {
        _idleTimer.Stop();
        TimeSpan idleFor = IdleFor();
        var now = DateTimeOffset.UtcNow;
        if (!_idle && idleFor >= IdleThreshold && !_foregroundIsFullscreen())
        {
            // The user left at their last input, not when we noticed: end the segment there.
            Log.Info($"User idle for {idleFor.TotalMinutes:0.0} min; usage paused.");
            bool wasAway = Away;
            _idle = true;
            Refresh(Max(now - idleFor, _openSince));
            RaiseAway(wasAway, now - idleFor);
        }
        else if (_idle && idleFor < IdleThreshold)
        {
            Log.Info("User back from idle; usage resumed.");
            bool wasAway = Away;
            _idle = false;
            Refresh(now - idleFor);
            RaiseAway(wasAway, now - idleFor);
        }
        else
        {
            ArmIdleTimer();
        }
    }

    /// <summary>Time since the last keyboard/mouse input in this session.</summary>
    public static TimeSpan IdleFor()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LASTINPUTINFO>() };
        if (!PInvoke.GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        // Both are 32-bit millisecond tick counts; unsigned subtraction handles the 49.7-day wrap.
        uint ms = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(ms);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
