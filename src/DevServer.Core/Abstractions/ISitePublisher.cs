using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Writes the sites of one installation to its settings (CR-53).</summary>
public interface ISitePublisher
{
    /// <summary>
    /// Makes the file hold exactly these sites. The value says whether it changed. A site that
    /// cannot be written is left out and reported, so that it does not cost the others theirs.
    /// HTTPS is added when the user turned it on and its port is free, or is held by this same
    /// service because it is <paramref name="running"/>.
    /// </summary>
    Task<OperationResult<bool>> PublishAsync(
        DeclaredSites declared,
        IReadOnlyList<ProjectSite> sites,
        bool running,
        CancellationToken cancellationToken = default);

    /// <summary>Whether what was last written serves HTTPS.</summary>
    bool ServesSecurely(DeclaredSites declared);

    /// <summary>
    /// Whether the web server's own address has a folder for each <see cref="ProjectSite.Path"/>. One
    /// installed before that existed does not until it is repaired.
    /// </summary>
    bool ServesFolders(DeclaredSites declared);
}

/// <summary>One Project as a web server needs to know it.</summary>
public sealed record ProjectSite
{
    public required string ProjectName { get; init; }

    public required string Host { get; init; }

    /// <summary>Other names it answers to.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    public required string Location { get; init; }

    /// <summary>The folder the user chose to publish, inside <see cref="Location"/>.</summary>
    public string? PublicFolder { get; init; }

    public required string RuntimeAddress { get; init; }

    /// <summary>Where the Project's own program answers, or null when the web server answers itself (CR-79).</summary>
    public int? AppPort { get; init; }

    /// <summary>Whether it answers on <c>::1</c> and not on <c>127.0.0.1</c>.</summary>
    public bool AppIsOnIpv6 { get; init; }

    /// <summary>Its folder under the web server's own address as well, or null for none.</summary>
    public string? Path { get; init; }
}
