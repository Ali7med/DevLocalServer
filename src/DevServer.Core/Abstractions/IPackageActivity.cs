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
