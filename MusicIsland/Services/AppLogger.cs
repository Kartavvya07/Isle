using System.IO;

namespace MusicIsland.Services;

public static class AppLogger
{
    private static readonly object SyncLock = new();
    private const long MaxLogSizeBytes = 1024 * 1024; // ~1 MB

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Isle");

    private static string LogFilePath => Path.Combine(LogDirectory, "log.txt");
    private static string OldLogFilePath => Path.Combine(LogDirectory, "log.old.txt");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null)
    {
        var full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", full);
    }

    private static void Write(string level, string message)
    {
        try
        {
            lock (SyncLock)
            {
                Directory.CreateDirectory(LogDirectory);

                if (File.Exists(LogFilePath))
                {
                    var info = new FileInfo(LogFilePath);
                    if (info.Length >= MaxLogSizeBytes)
                    {
                        if (File.Exists(OldLogFilePath))
                        {
                            File.Delete(OldLogFilePath);
                        }
                        File.Move(LogFilePath, OldLogFilePath);
                    }
                }

                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }
}
