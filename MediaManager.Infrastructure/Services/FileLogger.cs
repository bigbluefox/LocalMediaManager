using System.Text;
using MediaManager.Core.Configuration;
using MediaManager.Core.Services;

namespace MediaManager.Infrastructure.Services;

public sealed class FileLogger : IAppLogger, IDisposable
{
    private const int MaxRecentEntries = 500;
    private readonly object _sync = new();
    private readonly string _directory;
    private readonly List<LogEntry> _recent = [];

    // 常驻追加写入流：避免每条日志都打开/关闭一次文件（扫描时每秒数千条日志）
    private StreamWriter? _writer;
    private string _writerDate = "";

    public FileLogger(AppOptions options)
    {
        _directory = options.LogDirectory;
        Directory.CreateDirectory(_directory);
        Info($"日志目录：{_directory}");
    }

    public event Action<LogEntry>? EntryAdded;

    public IReadOnlyList<LogEntry> RecentEntries
    {
        get
        {
            lock (_sync) return _recent.ToArray();
        }
    }

    public void Debug(string message) => Write(LogEventLevel.Debug, message, null);

    public void Info(string message) => Write(LogEventLevel.Info, message, null);

    public void Warning(string message) => Write(LogEventLevel.Warning, message, null);

    public void Error(string message, Exception? exception = null) => Write(LogEventLevel.Error, message, exception);

    public void Dispose()
    {
        lock (_sync)
        {
            _writer?.Dispose();
            _writer = null;
            _writerDate = "";
        }
    }

    private void Write(LogEventLevel level, string message, Exception? exception)
    {
        var text = exception == null ? message : $"{message}{Environment.NewLine}{exception}";
        var entry = new LogEntry(DateTime.Now, level, text);

        lock (_sync)
        {
            _recent.Add(entry);
            if (_recent.Count > MaxRecentEntries) _recent.RemoveRange(0, _recent.Count - MaxRecentEntries);

            try
            {
                WriteToFile(entry.Time, level, text);
            }
            catch (Exception)
            {
                // 日志文件写入失败不能影响主流程
            }
        }

        EntryAdded?.Invoke(entry);
    }

    private void WriteToFile(DateTime time, LogEventLevel level, string text)
    {
        var date = time.ToString("yyyyMMdd");
        if (_writer == null || _writerDate != date)
        {
            _writer?.Dispose();
            var path = Path.Combine(_directory, $"app-{date}.log");
            // AutoFlush 保证每条日志都交给操作系统，与原先逐条追加写入的持久性一致
            _writer = new StreamWriter(
                new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read),
                Encoding.UTF8)
            {
                AutoFlush = true
            };
            _writerDate = date;
        }

        _writer.Write($"[{time:yyyy-MM-dd HH:mm:ss.fff}] [{level.ToString().ToUpperInvariant()}] {text}{Environment.NewLine}");
    }
}
