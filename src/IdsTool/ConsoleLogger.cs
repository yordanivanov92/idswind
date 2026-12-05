using Microsoft.Extensions.Logging;

namespace IdsTool;

/// <summary>Minimal console logger for the command-line tool.</summary>
internal sealed class ConsoleLogger(LogLevel min = LogLevel.Information) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => level >= min;

    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
    {
        if (!IsEnabled(level)) return;
        var tag = level switch { LogLevel.Warning => "WARN ", LogLevel.Error or LogLevel.Critical => "ERROR", _ => "     " };
        var line = $"{DateTime.Now:HH:mm:ss} {tag} {format(state, e)}";
        if (e is not null && level >= LogLevel.Error) line += $" [{e.GetType().Name}]";
        (level >= LogLevel.Warning ? Console.Error : Console.Out).WriteLine(line);
    }
}
