namespace Backdrop.Host;

/// <summary>
/// App lifetime without a main window: owns the tray icon, the Explorer-restart watcher and the
/// wallpaper window. Application.Run(context) ends when ExitThread() is called (tray → Quit).
/// </summary>
internal sealed class BackdropContext : ApplicationContext
{
    // Explorer may not have rebuilt Progman/WorkerW when TaskbarCreated arrives, so attach is
    // retried on a one-shot timer a bounded number of times (not a polling loop).
    private const int MaxAttachAttempts = 20;
    private const int RetryIntervalMs = 500;

    private readonly NotifyIcon _tray;
    private readonly ShellWatcher _shell;
    private readonly System.Windows.Forms.Timer _retryTimer;
    private readonly SynchronizationContext _uiContext;
    private WallpaperWindow? _wallpaper;
    private int _attempts;

    public BackdropContext()
    {
        // Creating the first WinForms control installs WindowsFormsSynchronizationContext on this
        // thread; make sure it exists now so we can queue work back onto the UI thread later.
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Quit Backdrop", null, (_, _) => ExitThread());

        // NotifyIcon re-adds itself when Explorer restarts (it handles TaskbarCreated internally).
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application, // placeholder until we have real art
            Text = "Backdrop",
            ContextMenuStrip = menu,
            Visible = true,
        };

        _retryTimer = new System.Windows.Forms.Timer { Interval = RetryIntervalMs };
        _retryTimer.Tick += (_, _) =>
        {
            _retryTimer.Stop();
            TryAttachOnce();
        };

        _shell = new ShellWatcher();
        _shell.ExplorerRestarted += (_, _) =>
        {
            Log.Info("TaskbarCreated received (Explorer restarted); re-attach queued.");
            // Return from the broadcast immediately: Explorer is waiting on every top-level
            // window's reply, so doing Win32 round-trips to it (or disposing WebView2) inside this
            // handler can stall. Post() runs StartAttach on our UI thread after we've replied.
            _uiContext.Post(_ => StartAttach(), null);
        };

        StartAttach();
    }

    private void StartAttach()
    {
        _retryTimer.Stop();
        _attempts = 0;

        // After an Explorer restart the old window's parent is gone (and with it, usually, our
        // HWND). Throw the whole window away and build a fresh one rather than repairing it.
        var old = _wallpaper;
        _wallpaper = null;
        if (old is not null)
        {
            try
            {
                old.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Expected after an Explorer crash/restart: the HWND tree (and WebView2's hosting
                // window) was destroyed underneath us, so teardown can fail. The object is garbage
                // either way; log it and carry on attaching a fresh window.
                Log.Error("Disposing the orphaned wallpaper window failed (continuing)", ex);
            }
        }

        TryAttachOnce();
    }

    private void TryAttachOnce()
    {
        _attempts++;
        var target = DesktopAttacher.FindTarget();
        if (target is null && _attempts % 5 == 1)
        {
            Log.Info($"Desktop not ready yet (attempt {_attempts}).");
        }

        if (target is { } t)
        {
            Log.Info($"Attaching: layout={t.Layout}, parent=0x{(nint)t.Parent.Value:X} (attempt {_attempts}).");
            _wallpaper = new WallpaperWindow(t);
            _wallpaper.AttachAndShow();
            return;
        }

        if (_attempts < MaxAttachAttempts)
        {
            _retryTimer.Start();
        }
        else
        {
            Log.Error($"Could not find the desktop window after {_attempts} attempts; giving up until Explorer restarts.");
        }
    }

    protected override void ExitThreadCore()
    {
        _retryTimer.Stop();
        _retryTimer.Dispose();
        _shell.Dispose();
        _wallpaper?.Dispose();
        _wallpaper = null;

        _tray.Visible = false; // removes the icon immediately instead of leaving a ghost until hover
        _tray.ContextMenuStrip?.Dispose();
        _tray.Dispose();

        DesktopAttacher.RefreshWallpaper();
        base.ExitThreadCore();
    }
}
