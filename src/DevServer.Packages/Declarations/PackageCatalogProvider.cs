using DevServer.Core.Abstractions;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Holds the catalog between the moment the container is built and the moment it is loaded.
/// </summary>
/// <remarks>
/// <para>
/// It exists because of an ordering the startup sequence fixes and the container cannot:
/// §14.2 builds the container at stage 6 and loads the declarative catalog at stage 10.
/// The catalog comes from an asynchronous read, so it cannot be produced by a container
/// factory — and a factory that blocked on that read would block on whichever thread
/// resolved the first service, which on this application is the dispatcher.
/// </para>
/// <para>
/// <b>Reading before stage 10 throws, and that is deliberate.</b> The alternative — an
/// empty catalog until it is filled — turns a startup-ordering defect into a Package list
/// that is simply empty, which looks exactly like a machine with nothing installed. A
/// defect is not an operational condition, and §17.2 reserves exceptions for defects.
/// </para>
/// <para>
/// Stage 10 always sets something, including when loading fails: the catalog is then empty
/// and the condition is reported. So "never set" can only mean stage 10 did not run, which
/// is the one case worth failing loudly on.
/// </para>
/// </remarks>
public sealed class PackageCatalogProvider
{
    private PackageCatalog? _catalog;

    private PackageCatalog? _shipped;

    /// <summary>Whether stage 10 has run.</summary>
    public bool IsLoaded => _catalog is not null;

    /// <summary>The loaded catalog.</summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when read before the catalog has been loaded.
    /// </exception>
    public PackageCatalog Current =>
        _catalog ?? throw new InvalidOperationException(
            "The package catalog was read before startup stage 10 loaded it. " +
            "A consumer resolved earlier than the sequence in 14-SOLUTION_ARCHITECTURE.md §14.2 allows.");

    /// <summary>Publishes the shipped catalog. Called once, by startup stage 10.</summary>
    /// <remarks>
    /// Replacing rather than merging: a second load is a fresh reading of shipped content,
    /// and combining two readings would leave declarations alive that the newer reading
    /// rejected.
    /// </remarks>
    public void Set(PackageCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        _shipped = catalog;
        _catalog = catalog;
    }

    /// <summary>The catalog as it was shipped, without anything a provider published since.</summary>
    public PackageCatalog Shipped => _shipped ?? Current;

    /// <summary>
    /// Offers these versions beside the shipped ones, replacing any offered earlier (CR-54).
    /// </summary>
    internal void Extend(IEnumerable<ProviderRelease> releases) => _catalog = Shipped.With(releases);
}
