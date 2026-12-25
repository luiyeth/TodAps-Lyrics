namespace LyricOverlay.Diagnostics;

/// <summary>
/// Small local log for support. It holds error types and messages, never song titles or lyrics,
/// and nothing is sent anywhere.
/// </summary>
static class Log
{
    private const long Limit = 512 * 1024;
    private static readonly object Gate = new();
    private static string? _path;
    private static string _last = "";
    private static long _lastAt;

    public static void Open(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            _path = Path.Combine(folder, "app.log");
            Info($"TodAps Lyrics {AppInfo.Version} · {Environment.OSVersion.Version}");
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.Message); }
    }

    public static void Error(string msg, Exception e) => Write("ERROR", $"{msg}: {e.GetType().Name}: {e.Message}");
    public static void Info(string msg) => Write("INFO", msg);

    private static void Write(string level, string text)
    {
        System.Diagnostics.Debug.WriteLine(text);
        if (_path is null) return;
        lock (Gate)
        {
            // The session poll runs twice per second: do not repeat the same failure each time.
            var now = Environment.TickCount64;
            if (text == _last && now - _lastAt < 60_000) return;
            _last = text;
            _lastAt = now;
            try
            {
                if (File.Exists(_path) && new FileInfo(_path).Length > Limit) File.Move(_path, _path + ".1", true);
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {text.ReplaceLineEndings(" ")}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
