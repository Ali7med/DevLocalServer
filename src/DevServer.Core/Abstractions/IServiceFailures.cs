using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Finds out why a server did not start, from what it wrote about it.</summary>
public interface IServiceFailures
{
    /// <summary>
    /// The first of these problems that is a server which did not start, with what it said. Null when none is.
    /// Changes nothing.
    /// </summary>
    /// <param name="problems">What the start reported.</param>
    /// <param name="asked">The one that was to be started, when it is known.</param>
    Task<ServiceFailure?> ExplainAsync(
        IReadOnlyList<Problem> problems, ServiceSubject? asked = null, CancellationToken cancellationToken = default);
}

public sealed record ServiceFailure
{
    /// <summary>What to call it, with its version.</summary>
    public required string Name { get; init; }

    /// <summary>The line that says what is wrong, short enough to show, or null when it said nothing.</summary>
    public string? Said { get; init; }

    /// <summary>The log that line is in, as <see cref="ILogFiles"/> knows it.</summary>
    public required string Log { get; init; }

    /// <summary>The settings file the user may write in, when that is what the server complains about.</summary>
    public string? SettingsFile { get; init; }
}
