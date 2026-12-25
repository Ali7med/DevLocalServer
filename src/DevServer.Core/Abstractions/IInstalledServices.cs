using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// The one answer to "what is installed, and with which settings".
/// </summary>
/// <remarks>
/// It joins three facts that live in three places: the records of the Version Manager, the settings file of each
/// installation and the names in the catalog. Every page and capability that needs all three asks here.
/// </remarks>
public interface IInstalledServices
{
    /// <summary>Everything installed: in the order of the catalog, and of each Package the newest version first.</summary>
    /// <remarks>What the catalog no longer knows comes last. It has no <see cref="InstalledService.Package"/>.</remarks>
    Task<IReadOnlyList<InstalledService>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The same, and after it the servers that somebody else installed (CR-107). For whoever shows servers or works with
    /// what is in them, and for nobody who installs, repairs or checks.
    /// </summary>
    Task<IReadOnlyList<InstalledService>> EverythingAsync(CancellationToken cancellationToken = default) => ListAsync(cancellationToken);

    /// <summary>The installed versions of one Package, the newest first.</summary>
    Task<IReadOnlyList<InstalledService>> OfAsync(PackageId package, CancellationToken cancellationToken = default);
}

/// <summary>One installed version, with its settings and its name.</summary>
public sealed record InstalledService
{
    /// <summary>What the Service Manager is asked with. Its settings are empty when they could not be read.</summary>
    public required ServiceSubject Subject { get; init; }

    /// <summary>What was read of its settings, or why nothing was.</summary>
    public required OperationResult<PackageConfiguration> Settings { get; init; }

    /// <summary>What the catalog says about it. Null when the catalog no longer has it.</summary>
    public PackageSummary? Package { get; init; }

    public InstallationRecord Record => Subject.Installation;

    /// <summary>What to call the Package.</summary>
    public string Name => Package?.Name ?? Record.PackageId.Value;

    /// <summary>What to call this version of it.</summary>
    public string Title => $"{Name} {Record.Version}";
}
