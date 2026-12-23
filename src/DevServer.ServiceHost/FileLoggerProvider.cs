using System;
using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace DevServer.ServiceHost;

/// <summary>
/// Writes this host's own few lines to one file, for the runs that have no event log.
/// </summary>
/// <remarks>
/// A host started under the user's own account (CR-49) has a console nobody can see, so
/// without this the sentence explaining why a tool would not start is lost. Truncated at each
/// start: it answers "what happened to this run", and the tools keep their own logs.
/// </remarks>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly StreamWriter _writer;
    private const long MostBytes = 20 * 1024 * 1024;

    private readonly Lock _gate = new();

    public FileLoggerProvider(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        // Shared for reading, because the application reads it while this host is running.
        _writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete))
        {
            AutoFlush = true,
        };
    }

    /// <summary>
    /// Writes what the tool itself said, as it said it (CR-63). For one that keeps no log of its
    /// own, this is the only place its errors are.
    /// </summary>
    internal void WriteOutput(string line)
    {
        lock (_gate)
        {
            try
            {
                // Started again rather than allowed to fill the disk: a tool can repeat one
                // complaint for as long as it runs.
                if (_writer.BaseStream.Length > MostBytes)
                {
                    _writer.BaseStream.SetLength(0);
                }

                _writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // The same as below.
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this);

    public void Dispose()
    {
        lock (_gate)
        {
            _writer.Dispose();
        }
    }

    private void Write(LogLevel level, string message)
    {
        lock (_gate)
        {
            try
            {
                _writer.WriteLine($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{level}] {message}");
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // A full disk must not take a running database down with it.
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);

            // One line per entry, so the last line is the last thing that happened.
            owner.Write(logLevel, (exception is null ? message : $"{message} {exception.Message}").ReplaceLineEndings(" "));
        }
    }
}
