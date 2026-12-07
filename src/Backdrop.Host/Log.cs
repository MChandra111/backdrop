namespace Backdrop.Host;

/// <summary>
/// Minimal append-only log at %LOCALAPPDATA%\Backdrop\backdrop.log (a WinExe has no console).
/// Truncated at startup when it grows past 1 MB. Never throws.
/// </summary>
internal static class Log
{
    private static readonly string s_path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Backdrop", "backdrop.log");

    private static readonly object s_lock = new();

    static Log()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s_path)!);
            var info = new FileInfo(s_path);
            if (info.Exists && info.Length > 1_000_000)
            {
                info.Delete();
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static string FilePath => s_path;

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}:\n{ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (s_lock)
            {
                File.AppendAllText(s_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
