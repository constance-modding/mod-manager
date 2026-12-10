using System.Text;
using Microsoft.Extensions.Logging;

namespace Manager.App.Boot;

public sealed class FileLoggerFactory : ILoggerFactory
{
    private const long MaxLogBytes = 2 * 1024 * 1024;

    private readonly object _lock = new();
    private readonly string _logDirectory;

    public FileLoggerFactory(string logDirectory)
    {
        _logDirectory = logDirectory;
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(_logDirectory);
                string path = Path.Combine(_logDirectory, "app.log");
                RotateIfNeeded(path);

                StringBuilder builder = new();
                builder.Append('[').Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")).Append("] [")
                    .Append(level switch
                    {
                        LogLevel.Trace => "TRACE",
                        LogLevel.Debug => "DEBUG",
                        LogLevel.Information => "INFO",
                        LogLevel.Warning => "WARN",
                        LogLevel.Error => "ERROR",
                        LogLevel.Critical => "CRIT",
                        _ => "INFO",
                    })
                    .Append("] ").Append(category).Append(": ").Append(message);
                if (exception != null)
                {
                    builder.AppendLine().Append(exception);
                }

                builder.AppendLine();
                File.AppendAllText(path, builder.ToString(), Encoding.UTF8);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void RotateIfNeeded(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        var info = new FileInfo(path);
        if (info.Length < MaxLogBytes)
        {
            return;
        }

        string rotated = path + ".1";
        File.Delete(rotated);
        File.Move(path, rotated);
    }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerFactory _factory;
        private readonly string _category;

        public FileLogger(FileLoggerFactory factory, string category)
        {
            _factory = factory;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            _factory.Write(logLevel, _category, formatter(state, exception), exception);
        }
    }
}

public sealed class FileLogger<T> : ILogger<T>
{
    private readonly ILogger _inner;

    public FileLogger(ILoggerFactory factory)
    {
        _inner = factory.CreateLogger(typeof(T).FullName ?? typeof(T).Name);
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _inner.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => _inner.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        _inner.Log(logLevel, eventId, state, exception, formatter);
    }
}