using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace PitChief.Core.Logging;

/// <summary>
/// Writes log entries to one file per (local) day, <c>pitchief-yyyyMMdd.log</c> in <paramref name="folder"/>, and keeps
/// only the <see cref="MaxFiles"/> most recent ones. Thread-safe; I/O errors are swallowed because logging must never
/// break the app.
/// </summary>
/// <param name="folder">Target folder, e.g. <see cref="AppPaths.LogsFolder"/>; created on first write.</param>
/// <param name="clock">Source of the entry timestamps and of the file date.</param>
/// <param name="minLevel">Entries below this level are dropped.</param>
public sealed class FileLoggerProvider(string folder, IClock clock, LogLevel minLevel = LogLevel.Information) : ILoggerProvider
{
    public const int MaxFiles = 14;

    private const string FilePrefix = "pitchief-";
    private const string FileExtension = ".log";
    private const string DateFormat = "yyyyMMdd";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Lock _lock = new();
    private StreamWriter? _writer;
    private string? _currentDay;
    private bool _disposed;

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    private bool IsEnabled(LogLevel level) => level != LogLevel.None && level >= minLevel;

    private void Write(string category, LogLevel level, string message, Exception? exception)
    {
        var now = clock.UtcNow.ToLocalTime();
        var entry = new StringBuilder()
            .Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(LevelText(level)).Append("] ")
            .Append(category).Append(": ")
            .Append(message)
            .AppendLine();
        if (exception is not null) entry.Append(exception).AppendLine();

        lock (_lock)
        {
            if (_disposed) return;

            try
            {
                var writer = WriterFor(now);
                writer.Write(entry.ToString());
                writer.Flush();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Logging is best effort; a locked or full disk must not take the app down.
                _writer?.Dispose();
                _writer = null;
                _currentDay = null;
            }
        }
    }

    private StreamWriter WriterFor(DateTimeOffset now)
    {
        var day = now.ToString(DateFormat, CultureInfo.InvariantCulture);
        if (_writer is not null && day == _currentDay) return _writer;

        _writer?.Dispose();
        _writer = null;

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, FilePrefix + day + FileExtension);
        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, Utf8NoBom);
        _currentDay = day;

        DeleteOldFiles();
        return _writer;
    }

    private void DeleteOldFiles()
    {
        var stale = Directory.EnumerateFiles(folder, FilePrefix + "*" + FileExtension)
            .Where(IsDailyLog)
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal)
            .SkipLast(MaxFiles)
            .ToList();

        foreach (var file in stale)
        {
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsDailyLog(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Length == FilePrefix.Length + DateFormat.Length
            && DateTime.TryParseExact(
                name.AsSpan(FilePrefix.Length), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private static string LevelText(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "???",
    };

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => provider.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            if (!IsEnabled(logLevel)) return;

            provider.Write(category, logLevel, formatter(state, exception), exception);
        }
    }
}
