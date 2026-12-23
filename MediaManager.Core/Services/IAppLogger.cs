namespace MediaManager.Core.Services;

public enum LogEventLevel
{
    Debug,
    Info,
    Warning,
    Error
}

public sealed record LogEntry(DateTime Time, LogEventLevel Level, string Message);

public interface IAppLogger
{
    event Action<LogEntry>? EntryAdded;
    IReadOnlyList<LogEntry> RecentEntries { get; }
    void Debug(string message);
    void Info(string message);
    void Warning(string message);
    void Error(string message, Exception? exception = null);
}
