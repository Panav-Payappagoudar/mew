using System;
using System.Collections.Concurrent;
using System.IO;
using Browser.Core.Utilities;
using Microsoft.Extensions.Logging;

namespace Browser.Services;

public sealed class RingFileLoggerProvider : ILoggerProvider
{
    private const long MaxLogFileBytes = 2 * 1024 * 1024;
    private const int MaxRecentEntries = 100;

    private readonly string _logFilePath;
    private readonly string _previousLogFilePath;
    private readonly object _writeLock = new();
    private readonly ConcurrentQueue<string> _recentEntries = new();
    private int _writesSinceRotationCheck;

    public RingFileLoggerProvider(string logsDirectory)
    {
        Directory.CreateDirectory(logsDirectory);
        _logFilePath = Path.Combine(logsDirectory, "mew.log");
        _previousLogFilePath = Path.Combine(logsDirectory, "mew.previous.log");
        RotateIfOversized();
    }

    public ILogger CreateLogger(string categoryName) => new RingFileLogger(this, categoryName);

    public string[] GetRecentEntries() => _recentEntries.ToArray();

    public void ClearLogs()
    {
        while (_recentEntries.TryDequeue(out _))
        {
        }

        lock (_writeLock)
        {
            try { if (File.Exists(_logFilePath)) File.Delete(_logFilePath); } catch { }
            try { if (File.Exists(_previousLogFilePath)) File.Delete(_previousLogFilePath); } catch { }
        }
    }

    internal void WriteEntry(LogLevel level, string category, string message, Exception? exception)
    {
        var safeMsg = LogSanitizer.SanitizeTextForLog(message);
        var safeEx = exception is null ? null : LogSanitizer.SanitizeTextForLog(exception.Message);
        var line = exception is null
            ? $"[{DateTimeOffset.Now:HH:mm:ss.fff}] [{level}] {category}: {safeMsg}"
            : $"[{DateTimeOffset.Now:HH:mm:ss.fff}] [{level}] {category}: {safeMsg} | {exception.GetType().Name}: {safeEx}";

        _recentEntries.Enqueue(line);
        while (_recentEntries.Count > MaxRecentEntries && _recentEntries.TryDequeue(out _))
        {
        }

        lock (_writeLock)
        {
            try
            {
                if (++_writesSinceRotationCheck >= 100)
                {
                    _writesSinceRotationCheck = 0;
                    RotateIfOversized();
                }

                File.AppendAllText(_logFilePath, line + Environment.NewLine);
            }
            catch
            {
                // Avoid throwing inside logging sink
            }
        }
    }

    private void RotateIfOversized()
    {
        try
        {
            if (File.Exists(_logFilePath) && new FileInfo(_logFilePath).Length > MaxLogFileBytes)
            {
                File.Move(_logFilePath, _previousLogFilePath, overwrite: true);
            }
        }
        catch
        {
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
