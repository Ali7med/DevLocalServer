using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// The address of each Project, and the web server settings that make it answer (CR-53).
/// </summary>
/// <remarks>
/// A Project has a site when the Environment assigned to it supplies a Package that declares
/// how it serves sites. Nothing is stored: sites are worked out from the Projects and
/// Environments each time, so they cannot disagree with them.
/// </remarks>
public interface IProjectSites
{
    /// <summary>
    /// Writes the sites a Package's service is about to serve. The value says whether they
    /// changed, in which case a service already <paramref name="running"/> has to be restarted
    /// to serve them.
    /// </summary>
    Task<OperationResult<bool>> PrepareAsync(
        ServiceSubject subject, bool running, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the web server was told about this Project as it is now. Running services alone do
    /// not say so: another Project may have started them, and the address then shows its page.
    /// True for a Project that has no site.
    /// </summary>
    Task<bool> IsServedAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether the Project's web server refuses names it does not know. One that was last started by an
    /// earlier version of this application does not. False for a Project without a web server.
    /// </summary>
    Task<bool> RefusesUnknownNamesAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>Where each Project is served. A Project without a site is absent.</summary>
    Task<IReadOnlyDictionary<ProjectId, Uri>> AddressesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Where the Project's web server listens on this computer, or null for a Project without one. It is
    /// the server's own address: which site answers there depends on the name that is asked for.
    /// </summary>
    Task<Uri?> OriginAsync(ProjectId projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether what a server serves now needs one of these Packages (CR-88). It does not when every Project
    /// that was started on it runs on something else, such as a program of its own.
    /// </summary>
    Task<bool> NeedsAsync(
        PackageId server, string version, IReadOnlyCollection<PackageId> packages, CancellationToken cancellationToken = default);
}
