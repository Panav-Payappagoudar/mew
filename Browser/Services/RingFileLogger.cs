using System;
using System.Collections.Concurrent;
using System.IO;
using Microsoft.Extensions.Logging;

namespace Browser.Services;

public sealed class RingFileLoggerProvider : ILoggerProvider
{
    private readonly string _logFilePath;
    private readonly object _writeLock = new();
    private readonly ConcurrentQueue<string> _recentEntries = new();
    private const int MaxRecentEntries = 200;

    public RingFileLoggerProvider(string logsDirectory)
    {
        Directory.CreateDirectory(logsDirectory);
        _logFilePath = Path.Combine(logsDirectory, "mew.log");
    }

    public ILogger CreateLogger(string categoryName) => new RingFileLogger(this, categoryName);

    public string[] GetRecentEntries() => _recentEntries.ToArray();

    internal void WriteEntry(LogLevel level, string category, string message, Exception? exception)
    {
        var line = exception is null
            ? $"[{DateTimeOffset.Now:HH:mm:ss.fff}] [{level}] {category}: {message}"
            : $"[{DateTimeOffset.Now:HH:mm:ss.fff}] [{level}] {category}: {message} | {exception.GetType().Name}: {exception.Message}";

        _recentEntries.Enqueue(line);
        while (_recentEntries.Count > MaxRecentEntries && _recentEntries.TryDequeue(out _))
        {
        }

        lock (_writeLock)
        {
            try
            {
                File.AppendAllText(_logFilePath, line + Environment.NewLine);
            }
            catch
            {
                // Avoid throwing inside logging sink
            }
        }
    }

    public void Dispose()
    {
    }

    private sealed class RingFileLogger : ILogger
    {
        private readonly RingFileLoggerProvider _provider;
        private readonly string _category;

        public RingFileLogger(RingFileLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            _provider.WriteEntry(logLevel, _category, formatter(state, exception), exception);
        }
    }
}
