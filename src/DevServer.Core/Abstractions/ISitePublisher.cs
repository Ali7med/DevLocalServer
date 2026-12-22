using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Writes the sites of one installation to its settings (CR-53).</summary>
public interface ISitePublisher
{
    /// <summary>
    /// Makes the file hold exactly these sites. The value says whether it changed. A site that
    /// cannot be written is left out and reported, so that it does not cost the others theirs.
    /// </summary>
    Task<OperationResult<bool>> PublishAsync(
        DeclaredSites declared,
        IReadOnlyList<ProjectSite> sites,
        CancellationToken cancellationToken = default);
}

/// <summary>One Project as a web server needs to know it.</summary>
public sealed record ProjectSite
{
    public required string ProjectName { get; init; }

    public required string Host { get; init; }

    public required string Location { get; init; }

    /// <summary>The folder the user chose to publish, inside <see cref="Location"/>.</summary>
    public string? PublicFolder { get; init; }

    public required string RuntimeAddress { get; init; }
}
