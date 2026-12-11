using System.IO;
using System.Text;

namespace PlasmaBar;

/// <summary>
/// Small dependency-free rolling file logger. One file per day, size capped,
/// old files pruned on startup. Never throws: logging must not take the app down.
/// </summary>
public static class FileLogger
{
    private const long MaxBytesPerFile = 2 * 1024 * 1024;
    private static readonly object Sync = new();
    private static bool _initialized;

    public static void Initialize()
    {
        lock (Sync)
        {
            if (_initialized)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(AppPaths.LogsDirectory);
                PruneOldLogs();
                _initialized = true;
            }
            catch
            {
                // Logging is best-effort.
            }
        }
    }

    public static void Debug(string message) => Write("DBG", message, null);
    public static void Info(string message) => Write("INF", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WRN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERR", message, ex);
    public static void Fatal(string message, Exception? ex = null) => Write("FTL", message, ex);

    private static void Write(string level, string message, Exception? exception)
    {
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogsDirectory);

                string file = Path.Combine(
                    AppPaths.LogsDirectory,
                    $"plasmabar-{DateTime.Now:yyyyMMdd}.log");

                if (File.Exists(file) && new FileInfo(file).Length > MaxBytesPerFile)
                {
                    file = Path.Combine(
                        AppPaths.LogsDirectory,
                        $"plasmabar-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                }

                var sb = new StringBuilder();
                sb.Append('[')
                  .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                  .Append("] [")
                  .Append(level)
                  .Append("] ")
                  .Append(message);

                if (exception is not null)
                {
                    sb.AppendLine();
                    sb.Append(exception);
                }

                sb.AppendLine();
                File.AppendAllText(file, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Ignore.
            }
        }
    }

    private static void PruneOldLogs()
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(AppPaths.LogsDirectory, "plasmabar-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
                {
                    File.Delete(file);
                }
            }
        }
        catch
        {
            // Ignore.
        }
    }
}
