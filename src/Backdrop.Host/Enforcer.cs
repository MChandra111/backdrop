using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Backdrop.Host;

/// <summary>
/// Applies the rules to the app in front, escalating per app and per day:
/// 1. notification ("limit reached — minimizing in 30 s"; also a 5-minute warning for limits),
/// 2. after the grace period, if it's still (or again) in front: minimize it,
/// 3. any later activation that day: <see cref="BlockOverlay"/>.
/// Protected (system) processes are never touched. Event-driven: re-evaluated on foreground
/// changes plus one one-shot timer for the next moment the verdict can change by itself.
/// </summary>
internal sealed class Enforcer : IDisposable
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WarnBefore = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PauseLength = TimeSpan.FromHours(1);

    private readonly UsageTracker _tracker;
    private readonly Func<IReadOnlyList<UsageRule>> _rules;
    private readonly Action<string> _notify;
    private readonly System.Windows.Forms.Timer _recheck = new();
    private readonly System.Windows.Forms.Timer _pauseTimer = new();
    private readonly BlockOverlay _overlay = new();

    // Escalation state, keyed "exe|yyyy-MM-dd" so it resets at midnight on its own.
    private readonly Dictionary<string, DateTime> _violatedAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _minimized = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _warned = new(StringComparer.OrdinalIgnoreCase);

    private AppInfo? _app;
    private HWND _window;
    private bool _ownWindow;

    public Enforcer(UsageTracker tracker, Func<IReadOnlyList<UsageRule>> rules, Action<string> notify)
    {
        _tracker = tracker;
        _rules = rules;
        _notify = notify;
        _recheck.Tick += (_, _) => Evaluate();
        _pauseTimer.Tick += (_, _) => Resume();
    }

    /// <summary>Blocking paused until this local time (null = active).</summary>
    public DateTime? PausedUntil { get; private set; }

    public event EventHandler? PauseChanged;

    /// <summary>The foreground changed. <paramref name="ownWindow"/>: one of Backdrop's windows
    /// (Settings, the overlay itself) — leave the overlay as it is.</summary>
    public void SetForeground(AppInfo? app, HWND window, bool ownWindow)
    {
        _app = app;
        _window = window;
        _ownWindow = ownWindow;
        Evaluate();
    }

    /// <summary>Rules or pause state changed: decide again for the app in front.</summary>
    public void Evaluate()
    {
        _recheck.Stop();
        if (_ownWindow)
        {
            return;
        }

        if (PausedUntil is not null || _app is not { } app || ProcessIdentity.IsProtected(app.Exe))
        {
            _overlay.HideOverlay();
            return;
        }

        var now = DateTime.Now;
        var verdict = RulesEngine.Evaluate(_rules(), app.Exe, _tracker.UsedToday(app.Exe), now);
        string key = $"{app.Exe}|{now:yyyy-MM-dd}";

        if (verdict.Blocked)
        {
            Escalate(app, key, verdict.Reason, now);
            if (_recheck.Enabled)
            {
                return; // grace-period timer armed; it re-evaluates first
            }
        }
        else
        {
            _overlay.HideOverlay();
            if (verdict.Remaining is { } left && left <= WarnBefore && _warned.Add(key))
            {
                _notify($"{app.DisplayName}: {Math.Ceiling(left.TotalMinutes):0} min left today.");
            }
        }

        // Next self-change: verdict.RecheckAt, or the 5-minute warning before a limit runs out.
        DateTime? next = verdict.RecheckAt;
        if (!verdict.Blocked && verdict.Remaining is { } r && r > WarnBefore)
        {
            var warnAt = now + r - WarnBefore;
            next = next is null || warnAt < next ? warnAt : next;
        }

        if (next is { } at)
        {
            // One-shot timer; +1 s so the budget is really used up when it fires.
            _recheck.Interval = (int)Math.Clamp((at - now).TotalMilliseconds + 1000, 1000, int.MaxValue);
            _recheck.Start();
        }
    }

    private void Escalate(AppInfo app, string key, string reason, DateTime now)
    {
        if (!_violatedAt.TryGetValue(key, out var first))
        {
            // Step 1: tell, give a grace period to save and wrap up.
            _violatedAt[key] = now;
            Log.Info($"Enforce {app.Exe}: notify ({reason}).");
            _notify($"{app.DisplayName}: {reason}. It will be minimized in {Grace.TotalSeconds:0} s.");
            ArmRecheck(Grace);
            return;
        }

        if (now - first < Grace)
        {
            ArmRecheck(first + Grace - now); // still in the grace period
            return;
        }

        if (_minimized.Add(key))
        {
            // Step 2: minimize. ShowWindow on another process's window is allowed (no injection);
            // an elevated app may ignore it (UIPI), which the overlay then covers next time.
            Log.Info($"Enforce {app.Exe}: minimize.");
            PInvoke.ShowWindow(_window, SHOW_WINDOW_CMD.SW_MINIMIZE);
            return;
        }

        // Step 3: overlay on every activation for the rest of the day.
        Log.Info($"Enforce {app.Exe}: overlay.");
        _overlay.ShowFor(app, _window, reason);
    }

    private void ArmRecheck(TimeSpan due)
    {
        _recheck.Stop();
        _recheck.Interval = (int)Math.Clamp(due.TotalMilliseconds + 250, 250, int.MaxValue);
        _recheck.Start();
    }

    /// <summary>Pause all blocking for an hour (the caller has run the 30 s confirmation).</summary>
    public void Pause()
    {
        PausedUntil = DateTime.Now + PauseLength;
        _pauseTimer.Stop();
        _pauseTimer.Interval = (int)PauseLength.TotalMilliseconds;
        _pauseTimer.Start();
        Log.Info($"Blocking paused until {PausedUntil:HH:mm}.");
        PauseChanged?.Invoke(this, EventArgs.Empty);
        Evaluate();
    }

    public void Resume()
    {
        if (PausedUntil is null)
        {
            return;
        }

        _pauseTimer.Stop();
        PausedUntil = null;
        Log.Info("Blocking resumed.");
        PauseChanged?.Invoke(this, EventArgs.Empty);
        Evaluate();
    }

    public void Dispose()
    {
        _recheck.Dispose();
        _pauseTimer.Dispose();
        _overlay.Dispose();
    }
}
