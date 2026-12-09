using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace Backdrop.Host;

/// <summary>
/// "Take a break" nudges: after <see cref="BreakSettings.AfterMinutes"/> at the screen without a
/// real break, one tray notification, then one every <see cref="BreakSettings.RepeatMinutes"/>.
/// A break is an absence (locked, asleep, idle) of at least <see cref="BreakSettings.AwayMinutes"/>.
/// Time in a fullscreen app counts, but a nudge due then is held until fullscreen ends, so a game
/// is never interrupted. A tray balloon never takes focus either way.
/// Driven by events plus ONE one-shot timer aimed at the next nudge (no polling while active).
/// </summary>
internal sealed class BreakNudge : IDisposable
{
    // While nobody is at the PC (and nothing told us they left, e.g. the desktop was in front so
    // the usage tracker had nothing to time), recheck now and then so the new stretch starts close
    // to when they return. Runs only in that state.
    private static readonly TimeSpan IdleRecheck = TimeSpan.FromMinutes(1);

    private readonly Func<bool> _foregroundIsFullscreen;
    private readonly Action<string> _notify;
    private readonly Action _playSound;
    private readonly System.Windows.Forms.Timer _timer = new();
    private BreakSettings _settings;
    private DateTimeOffset _stretchStart;
    private DateTimeOffset? _lastNudge;   // last nudge shown in this stretch
    private DateTimeOffset? _awaySince;   // set while the user is away
    private bool _pending;                // a nudge came due during fullscreen
    private bool _idleReset;              // "no input" detected by our own check (see OnTimer)

    public BreakNudge(BreakSettings settings, bool awayNow, Func<bool> foregroundIsFullscreen, Action<string> notify, Action playSound)
    {
        _playSound = playSound;
        _settings = settings;
        _foregroundIsFullscreen = foregroundIsFullscreen;
        _notify = notify;
        _timer.Tick += (_, _) => OnTimer();
        _stretchStart = DateTimeOffset.UtcNow;
        _awaySince = awayNow ? _stretchStart : null;
        Arm();
    }

    public void Reconfigure(BreakSettings settings)
    {
        _settings = settings;
        if (!settings.Enabled)
        {
            _pending = false;
        }

        Log.Info($"Breaks: {(settings.Enabled ? "on" : "off")}, after {settings.AfterMinutes} min, " +
            $"repeat {settings.RepeatMinutes} min, break = {settings.AwayMinutes} min away.");
        Arm();
    }

    /// <summary>From UsageTracker.AwayChanged: <paramref name="at"/> is when it really happened.</summary>
    public void SetAway(bool away, DateTimeOffset at)
    {
        if (away)
        {
            _awaySince ??= at;
            _timer.Stop();
            return;
        }

        if (_awaySince is { } since && at - since >= TimeSpan.FromMinutes(_settings.AwayMinutes))
        {
            NewStretch(at, $"back after {(at - since).TotalMinutes:0} min away");
        }

        _awaySince = null;
        Arm();
    }

    /// <summary>Foreground window or fullscreen state changed: deliver a held nudge once fullscreen ends.</summary>
    public void OnForegroundChanged()
    {
        if (_pending && _awaySince is null && !Fullscreen())
        {
            Show(DateTimeOffset.UtcNow, sound: false); // the sound already played when it came due
        }
    }

    public void Dispose() => _timer.Dispose();

    private DateTimeOffset NextDue => _lastNudge is { } last
        ? last + TimeSpan.FromMinutes(_settings.RepeatMinutes)
        : _stretchStart + TimeSpan.FromMinutes(_settings.AfterMinutes);

    private void NewStretch(DateTimeOffset at, string reason)
    {
        _stretchStart = at;
        _lastNudge = null;
        _pending = false;
        Log.Info($"Breaks: new stretch ({reason}).");
    }

    private void Arm(TimeSpan? due = null)
    {
        _timer.Stop();
        // Still armed while a nudge is held for fullscreen: each repeat plays the sound again.
        if (!_settings.Enabled || _awaySince is not null)
        {
            return;
        }

        due ??= NextDue - DateTimeOffset.UtcNow;
        // One-shot WinForms timer (WM_TIMER): late, never early, after sleep. Interval must fit an int.
        _timer.Interval = (int)Math.Clamp(due.Value.TotalMilliseconds, 1000, int.MaxValue);
        _timer.Start();
    }

    private void OnTimer()
    {
        _timer.Stop();
        var now = DateTimeOffset.UtcNow;
        bool fullscreen = Fullscreen();

        // Nobody has touched the PC for a break's length, yet no "away" event arrived (the usage
        // tracker only times idle while an app is in front). Don't nudge an empty desk: start the
        // stretch afresh and look again shortly, until input returns. A fullscreen video without
        // input still counts as screen time, as in the usage tracker.
        if (!fullscreen && UsageTracker.IdleFor() >= TimeSpan.FromMinutes(_settings.AwayMinutes))
        {
            if (!_idleReset)
            {
                Log.Info("Breaks: no input for a break's length; stretch restarts when you're back.");
            }

            _idleReset = true;
            _stretchStart = now;
            _lastNudge = null;
            Arm(IdleRecheck);
            return;
        }

        _idleReset = false;
        if (now < NextDue)
        {
            Arm();
        }
        else if (fullscreen)
        {
            // Windows holds toasts back under a fullscreen game, so play the sound now (heard in
            // the game) and show the toast once fullscreen ends. Counted as a nudge, so the next
            // sound comes a repeat interval later rather than straight away.
            _pending = true;
            _lastNudge = now;
            _playSound();
            Log.Info("Breaks: nudge held for fullscreen (sound played).");
            Arm();
        }
        else
        {
            Show(now);
        }
    }

    private void Show(DateTimeOffset now, bool sound = true)
    {
        if (sound)
        {
            _playSound();
        }

        _pending = false;
        _lastNudge = now;
        string text = $"{Duration(now - _stretchStart)} at the screen. {_settings.AwayMinutes} min away resets this.";
        Log.Info($"Breaks: nudge shown ({text}).");
        _notify(text);
        Arm();
    }

    /// <summary>A fullscreen app in front (our own check), or Windows itself saying "don't disturb":
    /// an exclusive-mode D3D game, presentation mode, or a fullscreen app it calls busy.</summary>
    private bool Fullscreen()
    {
        if (_foregroundIsFullscreen())
        {
            return true;
        }

        return PInvoke.SHQueryUserNotificationState(out var state).Succeeded
            && state is QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY
                or QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                or QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
    }

    private static string Duration(TimeSpan t)
    {
        int min = (int)Math.Round(t.TotalMinutes);
        int h = min / 60, m = min % 60;
        return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
    }
}
