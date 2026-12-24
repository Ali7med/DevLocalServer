using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Which Packages are being installed, updated, removed or repaired now, whoever asked for it (CR-87). A page
/// is built again each time it is opened, so what is running cannot be remembered by a page.
/// </summary>
public interface IPackageActivity
{
    /// <summary>Raised when one begins or ends, on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>What is running now, oldest first.</summary>
    IReadOnlyList<PackageWork> Current { get; }

    /// <summary>Says that work on a Package begins. Its own token has to be used, so that it can be stopped from here.</summary>
    IPackageWorkHandle Begin(PackageId package, PackageWorkKind kind, CancellationToken cancellationToken = default);

    /// <summary>Stops the work on one Package. Nothing happens when there is none.</summary>
    void Stop(PackageId package);

    /// <summary>
    /// Says that an operation has the files of a service in its hands, until what is returned is disposed.
    /// It stopped the service for that: the service did not end by itself, and may not be started on files
    /// that are half written.
    /// </summary>
    IDisposable Hold(ServiceName service);

    /// <summary>Whether an operation has the files of this service in its hands now.</summary>
    bool IsHeld(ServiceName service);
}

/// <summary>Held by whoever does the work, until it is over.</summary>
public interface IPackageWorkHandle : IDisposable
{
    CancellationToken Token { get; }
}

public sealed record PackageWork(PackageId Package, PackageWorkKind Kind);

public enum PackageWorkKind
{
    Install,
    Update,
    Remove,
    Repair,
}
