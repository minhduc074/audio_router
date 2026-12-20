namespace AudioRouter.Core.Audio;

public static class FileLog
{
    private static readonly object Gate = new();
    private static string? _directory;

    public static string LogDirectory
    {
        get
        {
            if (_directory is null)
            {
                _directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioRouter", "logs");
            }

            return _directory;
        }
    }

    public static string LogFilePath => Path.Combine(LogDirectory, $"audiorouter-{DateTime.Now:yyyyMMdd}.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // logging must never break audio routing
        }
    }
}
