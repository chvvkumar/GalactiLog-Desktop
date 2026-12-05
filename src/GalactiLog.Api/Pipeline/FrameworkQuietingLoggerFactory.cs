using Microsoft.Extensions.Logging;

namespace GalactiLog.Api.Pipeline;

// The server logs through the application's own logger factory, and two things the framework
// does there would be wrong in an application log:
//
//   Kestrel, the routing layer and the MCP library all write a line or more per request at
//   Information, which buries the scan. Their categories are held to Warning.
//
//   The generic host logs "Hosting failed to start" as an error with a stack trace when a port
//   is taken. That is an everyday condition ApiServer already reports, in words, as a warning
//   and a status; the host's own lifecycle categories are passed on at Debug, so the detail is
//   there for whoever turns the level down and is not an error for everybody else.
//
// The API's own categories pass through untouched.
//
// Dispose does nothing on purpose: the wrapped factory belongs to the application and outlives
// every server start.
internal sealed class FrameworkQuietingLoggerFactory(ILoggerFactory inner) : ILoggerFactory
{
    private const string HostLifecyclePrefix = "Microsoft.Extensions.Hosting.";

    private static readonly string[] FrameworkPrefixes = ["Microsoft.", "System.", "ModelContextProtocol."];

    public ILogger CreateLogger(string categoryName)
    {
        var logger = inner.CreateLogger(categoryName);
        if (categoryName.StartsWith(HostLifecyclePrefix, StringComparison.Ordinal))
        {
            return new FilteringLogger(logger, minimum: LogLevel.Warning, writeAs: LogLevel.Debug);
        }

        foreach (var prefix in FrameworkPrefixes)
        {
            if (categoryName.StartsWith(prefix, StringComparison.Ordinal))
            {
                return new FilteringLogger(logger, minimum: LogLevel.Warning, writeAs: null);
            }
        }

        return logger;
    }

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    // Drops what is below the minimum, and writes the rest at its own level or at a fixed one.
    private sealed class FilteringLogger(ILogger inner, LogLevel minimum, LogLevel? writeAs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum && inner.IsEnabled(writeAs ?? logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= minimum)
            {
                inner.Log(writeAs ?? logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
