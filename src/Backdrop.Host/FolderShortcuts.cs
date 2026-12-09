using System.ComponentModel;
using System.Diagnostics;

namespace Backdrop.Host;

/// <summary>
/// Folder tiles (the "folders" widget): availability checks and opening a folder in File Explorer.
/// The page only knows entry ids; every path comes from config.json, looked up per monitor.
/// </summary>
internal static class FolderShortcuts
{
    // Directory.Exists on an unreachable network share (or a sleeping NAS) can block for ~20 s in
    // the SMB client. Checks run on the thread pool and give up after this; a check that's still
    // stuck finishes on its own in the background and its answer is ignored.
    private static readonly TimeSpan s_checkTimeout = TimeSpan.FromMilliseconds(1500);

    /// <summary>True if the folder answered within the timeout. Never throws.</summary>
    public static async Task<bool> IsAvailableAsync(string path)
    {
        var check = Task.Run(() =>
        {
            try
            {
                return Directory.Exists(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return false;
            }
        });

        var winner = await Task.WhenAny(check, Task.Delay(s_checkTimeout)).ConfigureAwait(false);
        return winner == check && check.Result;
    }

    /// <summary>{type:"folders", items:[{id, name, available}]} for one monitor's list. Checks run in parallel.</summary>
    public static async Task<object> PayloadAsync(IReadOnlyList<FolderShortcut> folders)
    {
        var started = Stopwatch.StartNew();
        bool[] available = await Task.WhenAll(folders.Select(f => IsAvailableAsync(f.Path))).ConfigureAwait(false);
        var items = folders.Select((f, i) => new { id = f.Id, name = f.Name, available = available[i] }).ToList();
        int missing = available.Count(a => !a);
        Log.Info($"Folders checked: {folders.Count} in {started.ElapsedMilliseconds} ms" + (missing > 0 ? $", {missing} not reachable." : "."));
        return new { type = "folders", items };
    }

    /// <summary>Open the folder in File Explorer. Returns false (and logs) if it couldn't start.</summary>
    public static bool Open(string path)
    {
        try
        {
            // explorer.exe with the folder as its one argument — not ShellExecute on the path itself:
            // ShellExecute would *run* the target if config.json were edited to point at a program.
            // ArgumentList quotes the path, so spaces and commas are safe. The window is created by
            // the already-running Explorer, which owns the foreground after the desktop click, so it
            // opens in front without any SetForegroundWindow dance.
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add(path);
            using var _ = Process.Start(psi);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Error($"Opening a folder failed", ex);
            return false;
        }
    }
}
