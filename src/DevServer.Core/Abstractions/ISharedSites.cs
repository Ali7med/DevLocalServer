using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Lets people elsewhere open a Project's site for a while (CR-73).
/// </summary>
/// <remarks>
/// Nothing listens for them on this computer: a program connects out to its maker's servers, and they
/// hand the visitors on. Only the shared site answers, because only it knows the public name.
/// </remarks>
public interface ISharedSites
{
    /// <summary>The public addresses, while they work.</summary>
    IReadOnlyDictionary<ProjectId, Uri> Shared { get; }

    /// <summary>Raised on any thread, also when a connection ended by itself.</summary>
    event EventHandler? Changed;

    /// <summary>Whether the program this needs is installed. Sharing installs it otherwise.</summary>
    Task<bool> IsReadyAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts the Project if it does not run, and gives it a public address.</summary>
    Task<OperationResult<Uri>> ShareAsync(
        ProjectId project, IProgress<InstallProgress>? progress = null, CancellationToken cancellationToken = default);

    Task StopAsync(ProjectId project, CancellationToken cancellationToken = default);
}

/// <summary>
/// The names shared sites answer to now. Every process of this application sees the same ones, because
/// each of them writes the web server's settings. A name ends with the process that set it.
/// </summary>
public interface IPublicNames
{
    string? NameOf(ProjectId project);

    /// <summary>False when the other processes could not be told. The site must not be shared then.</summary>
    bool Set(ProjectId project, string name);

    void Remove(ProjectId project);
}

/// <summary>Reads from the declarations which Package can share, and how it is asked to (Rule 3).</summary>
public interface IDeclaredTunnelSource
{
    IReadOnlyList<PackageId> Tools();

    DeclaredTunnel? Tunnel(InstallationRecord record);
}

/// <param name="Arguments"><c>{address}</c> is the site on this computer, <c>{control}</c> where to be asked.</param>
/// <param name="NamePath">What to ask for the public name.</param>
/// <param name="NamePattern">Its first group is the name. Nothing else is accepted as one.</param>
/// <param name="ReadyPath">Answers with success once visitors get through.</param>
public sealed record DeclaredTunnel(
    string Executable, IReadOnlyList<string> Arguments, string NamePath, string NamePattern, string ReadyPath)
{
    public const string AddressPlaceholder = "{address}";

    public const string ControlPlaceholder = "{control}";
}

/// <summary>Runs the program that connects out.</summary>
public interface ITunnels
{
    /// <summary>Starts it and waits for the public name. Visitors may not get through yet.</summary>
    Task<OperationResult<ITunnel>> OpenAsync(DeclaredTunnel declared, Uri site, CancellationToken cancellationToken = default);
}

/// <summary>One running connection. Disposing ends it, and so does the end of this application, however it ends.</summary>
public interface ITunnel : IDisposable
{
    string Name { get; }

    bool HasEnded { get; }

    /// <summary>Raised once, on any thread, when the program ends by itself.</summary>
    event EventHandler? Ended;

    /// <summary>Waits until visitors get through.</summary>
    Task<OperationResult> ReadyAsync(CancellationToken cancellationToken = default);
}
