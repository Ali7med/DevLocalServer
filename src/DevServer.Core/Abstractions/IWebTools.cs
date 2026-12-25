using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Opens the pages that manage a database (CR-56).</summary>
public interface IWebTools
{
    /// <summary>The pages that can manage this database, installed ones only.</summary>
    Task<IReadOnlyList<WebTool>> ForAsync(PackageId database, CancellationToken cancellationToken = default);

    /// <summary>Whether the catalog has any page for this database.</summary>
    bool CanManage(PackageId database);

    /// <summary>Whether this Package is such a page, installed or not.</summary>
    bool IsPage(PackageId package);

    /// <summary>Where an installed page is, without starting anything. Null while nothing can serve it.</summary>
    Task<Uri?> AddressAsync(PackageId tool, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts everything the page needs and answers with its address.
    /// </summary>
    /// <param name="tool">The page to open.</param>
    /// <param name="database">
    /// The database to open it on, which is started too. Null for one it can manage: the one that is
    /// running, otherwise the first installed.
    /// </param>
    /// <param name="cancellationToken">Stops waiting. What has started stays started.</param>
    Task<OperationResult<Uri>> OpenAsync(
        PackageId tool,
        ServiceSubject? database,
        CancellationToken cancellationToken = default);

    /// <summary>The same, and shows one of the databases on that server.</summary>
    /// <param name="name">The database. A page that has no address for one shows the server.</param>
    Task<OperationResult<Uri>> OpenAsync(
        PackageId tool,
        ServiceSubject server,
        string name,
        CancellationToken cancellationToken = default);
}

/// <summary>An installed page.</summary>
public sealed record WebTool(PackageId PackageId, string Name);
