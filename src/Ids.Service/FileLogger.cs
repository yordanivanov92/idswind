using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Ids.Service;

/// <summary>
/// Rolling log: one file per day (ids-price-service-yyyyMMdd.log, local time), Information and above,
/// the newest <c>keep</c> files kept. "Open log" in the tray opens today's file.
/// </summary>
public sealed class FileLoggerProvider(string dir, TimeProvider clock, int keep = 30) : ILoggerProvider
{
    public const string Prefix = "ids-price-service-";
    private readonly Lock _lock = new();
    private string? _currentPath;

    public ILogger CreateLogger(string categoryName) => new FileLogger(this);

    public string TodaysFile => Path.Combine(dir, Prefix + clock.GetLocalNow().ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");

    private void Write(LogLevel level, string message, Exception? e)
    {
        var now = clock.GetLocalNow();
        var tag = level switch
        {
            LogLevel.Warning => "WARN ",
            LogLevel.Error or LogLevel.Critical => "ERROR",
            _ => "INFO ",
        };
        var line = $"{now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} {tag} {message}";
        // The whole exception (type, message, stack, inner ones), indented: what remote diagnosis needs.
        if (e is not null) line += Environment.NewLine + "    " + e.ToString().ReplaceLineEndings(Environment.NewLine + "    ");
        lock (_lock)
        {
            try
            {
                var path = TodaysFile;
                if (path != _currentPath)
                {
                    Directory.CreateDirectory(dir);
                    _currentPath = path;
                    Prune();
                }
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (IOException)
            {
                // Never let logging stop an update.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void Prune()
    {
        var old = Directory.GetFiles(dir, Prefix + "*.log").Order(StringComparer.Ordinal).ToList();
        if (!old.Contains(_currentPath!)) old.Add(_currentPath!);   // today's file counts, though not written yet
        foreach (var f in old.Order(StringComparer.Ordinal).SkipLast(keep))
            try { File.Delete(f); } catch (IOException) { }
    }

    public void Dispose() { }

    private sealed class FileLogger(FileLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
        {
            if (IsEnabled(level)) owner.Write(level, format(state, e), e);
        }
    }
}
