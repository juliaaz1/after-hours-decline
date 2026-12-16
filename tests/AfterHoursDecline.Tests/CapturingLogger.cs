using Microsoft.Extensions.Logging;

namespace AfterHoursDecline.Tests;

public sealed record LogEntry(LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> Values);

public sealed class CapturingLogger<T> : ILogger<T>
{
    public List<LogEntry> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var values = state as IReadOnlyList<KeyValuePair<string, object?>> ?? [];
        Entries.Add(new LogEntry(logLevel, formatter(state, exception), values.ToList()));
    }

    public IReadOnlyList<string> Messages => Entries.Select(e => e.Message).ToList();

    public IReadOnlyList<string> Information => Of(LogLevel.Information);

    public IReadOnlyList<string> Warnings => Of(LogLevel.Warning);

    public IReadOnlyList<string> Errors => Of(LogLevel.Error);

    private List<string> Of(LogLevel level) => Entries.Where(e => e.Level == level).Select(e => e.Message).ToList();

    public string AllText() =>
        string.Join('\n', Entries.Select(e =>
            e.Message + " | " + string.Join(", ", e.Values.Select(v => $"{v.Key}={v.Value}"))));
}
