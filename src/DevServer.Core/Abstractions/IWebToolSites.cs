using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Core.Abstractions;

/// <summary>The installed pages, ready to be served.</summary>
public interface IWebToolSites
{
    /// <summary>
    /// Writes the current list of databases for each installed page, and says how to serve it.
    /// </summary>
    Task<IReadOnlyList<WebToolSite>> PrepareAsync(CancellationToken cancellationToken = default);
}

/// <summary>One installed page and what runs it.</summary>
public sealed record WebToolSite
{
    public required DeclaredTool Tool { get; init; }

    public required ProjectSite Site { get; init; }

    /// <summary>The runtime chosen for it: the newest installed one it supports.</summary>
    public required ServiceSubject Runtime { get; init; }
}
