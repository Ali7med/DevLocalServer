using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Projects what an installed version will listen on, out of its declaration.
/// </summary>
/// <remarks>
/// <para>
/// The same arrangement as <see cref="IPackageIndexSource"/> and
/// <see cref="IEnvironmentProbe"/>'s discovery plan: the Package Definition layer reads
/// the declaration and hands the Core a neutral shape. Without it, a port-conflict rule in
/// the Core would have to reach into <c>PackageConfiguration.Values["port"]</c> — and a
/// Core that knows <c>port</c> is a configuration key is a Core that will grow a branch
/// for the first Package declaring two of them, which is exactly the erosion Rule 3
/// describes.
/// </para>
/// <para>
/// The configuration values are passed in rather than read here, so this stays a
/// projection over data it was given. `14` §5.6: the Package Definition layer decides what
/// a declaration means and performs no IO of its own.
/// </para>
/// </remarks>
public interface IServiceEndpointSource
{
    /// <summary>
    /// The ports one installed version would bind, given its configuration.
    /// </summary>
    /// <remarks>
    /// Empty for a Package that declares no service — most Command Line Tools and
    /// Development Tools — and empty is an answer, not a failure.
    /// </remarks>
    IReadOnlyList<DeclaredEndpoint> Endpoints(
        PackageId packageId,
        IReadOnlyDictionary<string, string> configurationValues);
}

/// <summary>A port an installed version is expected to bind when it runs.</summary>
public sealed record DeclaredEndpoint
{
    public required int Port { get; init; }

    /// <summary>
    /// How the declared service is named in the report.
    /// </summary>
    /// <remarks>
    /// The executable the declaration names for the service, relative to the installed
    /// root — the one identifier a declaration actually carries at this stage, and one the
    /// developer can recognize. A label invented here would name the service something
    /// that appears nowhere they could look it up.
    /// </remarks>
    public required string ServiceLabel { get; init; }
}
