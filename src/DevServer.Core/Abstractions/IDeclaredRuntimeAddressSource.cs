using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Offers, out of the declarations, the service address an installed dependency exposes —
/// the value a Package being configured would otherwise ask the developer to type by hand.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-39.</b> A web server declares <c>dependsOn: php</c>, and CR-40 gave PHP a declared
/// service with a port. The chain therefore exists — a Package → its declared dependency →
/// that dependency's declared service port — and Rule 12 says the application must not ask a
/// developer for a fact the catalog already states. So instead of shipping a hard-coded
/// <c>runtimeAddress</c> suggestion in every server (the CR-38 interim), the address is
/// offered from the dependency: <c>127.0.0.1:{that port}</c>, keyed by the placeholder it
/// fills. The configuration screen proposes it as the default and the developer may replace
/// it — offered, not imposed, because they may run the runtime somewhere this application did
/// not put it.
/// </para>
/// <para>
/// The fact is read from declarations, so it is established here rather than by the caller:
/// only the Package Definition layer may read one (Rule 3, <c>14</c> §5.6). This is the
/// arrangement <see cref="IServiceEndpointSource"/>, <see cref="IDeclaredRequirementSource"/>
/// and <see cref="IDeclaredValueSource"/> already establish — L2 projects a declaration into
/// a neutral shape (a name-to-value map the caller applies without knowing what a declaration
/// looks like), and the format never crosses the seam.
/// </para>
/// <para>
/// <b>The installed set is passed in, not queried.</b> A projection over data it is handed,
/// performing no IO (§5.6): whether a dependency is installed is the caller's fact, and an
/// address is offered only for a dependency that is actually present. The alternative — this
/// layer reading the installed store — would give it an IO dependency the whole arrangement
/// exists to keep out of it.
/// </para>
/// </remarks>
public interface IDeclaredRuntimeAddressSource
{
    /// <summary>
    /// The cross-package addresses to offer for the Package being configured, keyed by the
    /// placeholder each fills.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Empty is the ordinary answer, and it is an answer rather than a failure: a Package with
    /// no declared dependency that declares a service, or one whose such dependency is not in
    /// <paramref name="installed"/>, is offered nothing — and the field the address would have
    /// filled stays empty, where the CR-29b refusal-before-approval applies as it does for any
    /// value the developer has not supplied. Nothing is fabricated for a dependency that is
    /// absent.
    /// </para>
    /// <para>
    /// The value is <c>127.0.0.1:{port}</c> — loopback, because the address names a gateway on
    /// this machine, and the port is the dependency's declared service port resolved against
    /// the dependency's own suggestions. It is a suggestion the caller lays over the field's
    /// default, never a setting written anywhere.
    /// </para>
    /// </remarks>
    /// <param name="packageId">The Package whose configuration screen is being built.</param>
    /// <param name="installed">The Packages currently installed, so an address is offered only for a present dependency.</param>
    IReadOnlyDictionary<string, string> Offered(PackageId packageId, IReadOnlyCollection<PackageId> installed);
}
