using System.Collections.ObjectModel;
using Microsoft.Extensions.Logging;

namespace Mediateca.Ui.Services;

public sealed record LogEntry(DateTimeOffset At, string Level, string Message)
{
    public string TimeText => At.ToLocalTime().ToString("HH:mm:ss");
}

public sealed class LogBuffer : ILoggerProvider
{
    public static int DefaultCapacity { get; } = 500;

    private readonly Lock _gate = new();
    private readonly Queue<LogEntry> _entries = new();

    public LogBuffer()
        : this(DefaultCapacity)
    {
    }

    public LogBuffer(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
    }

    public ObservableCollection<LogEntry> Entries { get; } = [];

    public int Capacity { get; }

    public ILogger CreateLogger(string categoryName) => new BufferLogger(this);

    public void Dispose()
    {
        // Il buffer vive in memoria: nessuna risorsa non gestita da rilasciare.
    }

    private void Add(DateTimeOffset at, string level, string message)
    {
        var entry = new LogEntry(at, level, message);
        lock (_gate)
        {
            if (Entries.Count >= Capacity && Entries.Count > 0)
            {
                Entries.RemoveAt(0);
                _entries.Dequeue();
            }

            _entries.Enqueue(entry);
            Entries.Add(entry);
        }
    }

    private sealed class BufferLogger(LogBuffer buffer) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => new LogScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var level = eventId.Id == 0 ? logLevel.ToString() : $"{logLevel}#{eventId.Id}";
            if (exception is not null)
            {
                buffer.Add(DateTimeOffset.Now, level, formatter(state, exception) + " | " + exception.Message);
                return;
            }

            buffer.Add(DateTimeOffset.Now, level, formatter(state, exception));
        }

        private sealed class LogScope(object state) : IDisposable
        {
            public object State { get; } = state;

            public void Dispose()
            {
                // Lo scope è solo informativo: non possiede risorse da rilasciare.
            }
        }
    }
}
