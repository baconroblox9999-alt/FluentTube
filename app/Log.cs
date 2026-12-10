namespace YtClient;

/// <summary>Tiny file logger: %LOCALAPPDATA%\YtClient\crash.log</summary>
public static class Log
{
    static readonly object Gate = new();

    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.Dir);
                File.AppendAllText(Path.Combine(AppSettings.Dir, "crash.log"), $"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            }
        }
        catch { /* logging must never crash the app */ }
    }
}
