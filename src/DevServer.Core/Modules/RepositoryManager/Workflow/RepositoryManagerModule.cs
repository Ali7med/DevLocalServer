using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.RepositoryManager.Workflow;

/// <summary>
/// The Repository Manager: the one type that realizes <see cref="IRepositoryOperations"/>.
/// </summary>
/// <remarks>
/// <para>
/// Composed of the workflows rather than containing them, so each stays independently
/// testable and none of them is reachable from outside the module. That is §6.14 rule 5a in
/// practice: the contract is the module's whole public surface, and the conformance suite
/// fails the build if another module reaches past it.
/// </para>
/// <para>
/// <b>This module uses no other module.</b> `02` draws one edge into the Repository Manager
/// — from the Package Manager — and none out of it. Reaching the Version Manager to order a
/// version list, or the Package Manager to ask what is installed, would each be an edge the
/// specification does not have, and the conformance suite fails the build for either.
/// </para>
/// <para>
/// Search, version listing and repository status answer from the shipped catalog, the
/// shipped integrity index and the local cache. None of them touches the network, so
/// opening a package screen costs nothing, works offline, and cannot become a series of
/// requests to a vendor.
/// </para>
/// </remarks>
public sealed class RepositoryManagerModule : IRepositoryOperations
{
    private readonly SearchWorkflow _search;
    private readonly VersionListingWorkflow _versions;
    private readonly IArtifactSource _artifacts;

    /// <summary>Creates the module over the catalog, the definitions, the cache and the transport.</summary>
    /// <remarks>
    /// The transport is taken as a contract and handed the request unchanged. Reimplementing
    /// any part of retrieval here would create a second path to an artifact, and the second
    /// path is always the one that forgets to verify (CR-22).
    /// </remarks>
    public RepositoryManagerModule(
        IPackageIndexSource index,
        IRepositoryDefinitionStore repositories,
        IArtifactCache cache,
        IIntegrityIndex integrity,
        IArtifactSource artifacts,
        ILogger<RepositoryManagerModule> log)
    {
        _artifacts = artifacts;
        _versions = new VersionListingWorkflow(index, repositories, cache, integrity, log);

        // The search consults through the version listing rather than beside it. Two
        // consultations of one operation read the configuration twice and can disagree
        // about which repositories answered — and disagreeing about that is precisely what
        // `06`'s availability clause has to be able to report on.
        _search = new SearchWorkflow(_versions, log);
    }

    /// <summary>Searches the configured repositories for Packages.</summary>
    public Task<SearchOutcome> SearchAsync(
        SearchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _search.RunAsync(request, cancellationToken);
    }

    /// <summary>Lists the versions of one Package, with where each can be had.</summary>
    public Task<VersionListing> VersionsAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        _versions.RunAsync(packageId, cancellationToken);

    /// <summary>Reports the state of each configured repository.</summary>
    public Task<IReadOnlyList<RepositoryStatus>> RepositoriesAsync(
        CancellationToken cancellationToken = default) =>
        _search.RepositoriesAsync(cancellationToken);

    /// <summary>Retrieves one artifact and verifies it before returning it.</summary>
    /// <remarks>
    /// A delegation that adds nothing, deliberately. The transport verifies inside
    /// retrieval so that no caller can forget to; a module that unwrapped the result, or
    /// answered from the cache itself, would be exactly the second caller that does.
    /// </remarks>
    public Task<OperationResult<RetrievedArtifact>> RetrieveAsync(
        ArtifactRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _artifacts.RetrieveAsync(request, progress, cancellationToken);
    }
}
