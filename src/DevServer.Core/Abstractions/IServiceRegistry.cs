using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Registers, deregisters and controls a Windows service.
/// </summary>
/// <remarks>
/// <para>
/// CR-3: a controllable service is registered with the Service Control Manager, and
/// registration and deregistration go through the elevated helper <b>and nowhere else</b>.
/// This is the seam that boundary is drawn at — the same arrangement
/// <see cref="IMachinePathRegistry"/> already occupies, for the same reason: the mechanism
/// is a second process with its own manifest, and a module that launched it directly would
/// be L4 reaching into L1.
/// </para>
/// <para>
/// <b>An outward capability, not a module.</b> It belongs to no module and every module may
/// depend on it (`14` §6.13, §6.14 rule 3). That is what makes CR-3(a) buildable at all:
/// removal has to deregister, removal is the Package Manager's, and `02` draws no edge from
/// the Package Manager to the Service Manager. A capability both may use is the shape the
/// architecture already has for the search path, and inventing an edge would have been the
/// erosion the conformance suite exists to catch.
/// </para>
/// <para>
/// <b>Two of the five members prompt and three do not.</b> Registering and deregistering
/// are privileged; reading, starting and stopping are done against a service this
/// application registered, which was granted control to the account that installed it. The
/// division is stated in each member rather than in a flag, because a caller has to know
/// which of its actions will put a consent prompt in front of the user.
/// </para>
/// </remarks>
public interface IServiceRegistry
{
    /// <summary>
    /// Whether a registration denies the user write to the installed root until it is taken away
    /// (CR-36). False for the user's own programs (CR-49), which lock nothing.
    /// </summary>
    bool LocksInstallRoot => false;

    /// <summary>What the machine currently holds under this name.</summary>
    /// <remarks>
    /// Never prompts. Asked before deregistering, so a removal of a Package that declares
    /// no service raises no consent prompt at all — and asked before offering a control, so
    /// a screen does not offer to start something that is not there.
    /// </remarks>
    ServiceRegistryEntry Query(ServiceName name);

    /// <summary>
    /// Registers the generic service host against one installed version, in place of an entry that
    /// is already there when <see cref="LocksInstallRoot"/> is false.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-34: every controllable service in this catalog is registered as <em>one</em> image
    /// plus arguments, so there is no per-tool registration path and no <c>kind</c> anywhere
    /// to select one. What varies between two Packages is data — the executable the host
    /// launches, its arguments, the display name, the start type and the account.
    /// </para>
    /// <para>
    /// <b>Raises a consent prompt, and may be declined.</b> Declining is reported as its own
    /// condition rather than as a failure (CR-13 revision 2 consequence 4): the installation
    /// is in place and working, and what the user does not have is a service they can
    /// control — which is a state to describe, not a fault to report.
    /// </para>
    /// </remarks>
    Task<OperationResult> RegisterAsync(ServiceRegistration registration, CancellationToken cancellationToken = default);

    /// <summary>Takes the service entry off the machine, and restores the installed root's write access.</summary>
    /// <remarks>
    /// <para>
    /// <b>Absent is success.</b> The requested state is the state that holds, and a removal
    /// that reported a failure because the entry had already gone would invite a second
    /// removal of a Package that is no longer there. Raises a consent prompt.
    /// </para>
    /// <para>
    /// <b>The installed root is passed so registration's access-tightening can be undone here
    /// (CR-36).</b> Registration denied the interactive user write to the root, so an unelevated
    /// deletion cannot touch it until this restores write — and because this runs elevated and
    /// the removal workflow calls it <em>before</em> it deletes, the write is back in time for
    /// the deletion. A deregistration with no files to delete behind it passes the root anyway;
    /// loosening a root that was never tightened does nothing.
    /// </para>
    /// </remarks>
    Task<OperationResult> DeregisterAsync(
        ServiceName name,
        string installRoot,
        CancellationToken cancellationToken = default);

    /// <summary>Asks the Service Control Manager to start the service.</summary>
    /// <remarks>
    /// Returns when the Service Control Manager reports the start accepted or refused — not
    /// when the tool inside the host is serving. Readiness is a separate observation and it
    /// belongs to the caller, because only the caller knows what the tool declared as
    /// evidence of being ready.
    /// </remarks>
    Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default);

    /// <summary>Asks the Service Control Manager to stop the service.</summary>
    /// <remarks>
    /// Bounded and cooperative. A service that has not stopped within the bound is reported
    /// and left alone rather than terminated: a database server killed mid-write is exactly
    /// the partially written state Rule 13 exists to prevent (`14` §15.4).
    /// </remarks>
    Task<OperationResult> StopAsync(ServiceName name, CancellationToken cancellationToken = default);
}

/// <summary>What the machine holds under one service name.</summary>
/// <remarks>
/// A record rather than a bare <see cref="ServiceRunState"/>, because "is there an entry"
/// and "what is it doing" are answered together by one query and separating them would have
/// every caller ask twice and reason about two answers that may have been taken at two
/// different moments.
/// </remarks>
public sealed record ServiceRegistryEntry
{
    /// <summary>Whether an entry by that name exists at all.</summary>
    public required bool IsRegistered { get; init; }

    /// <summary>What it is doing.</summary>
    public required ServiceRunState State { get; init; }

    /// <summary>How Windows will start it, when it is registered.</summary>
    public ServiceStartType? StartType { get; init; }

    /// <summary>The answer for a name nothing on this machine holds.</summary>
    public static ServiceRegistryEntry Absent { get; } = new()
    {
        IsRegistered = false,
        State = ServiceRunState.NotRegistered,
    };

    /// <summary>
    /// The answer when the machine could not be questioned.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="Absent"/> on purpose. A query that failed has not
    /// established that nothing is registered, and reporting absence from a failure is how a
    /// second registration comes to be attempted over an entry that is already there.
    /// </remarks>
    public static ServiceRegistryEntry Unreadable { get; } = new()
    {
        IsRegistered = false,
        State = ServiceRunState.Unknown,
    };
}

/// <summary>Everything the elevated helper needs to create one service entry.</summary>
/// <remarks>
/// <see cref="Executable"/> and <see cref="Arguments"/> describe the <em>tool</em>, never
/// the image. The image is the one generic service host this project ships (CR-34); which
/// file that is and where it lives is resolved by the realization of this contract at run
/// time, so no layer above L1 holds a path to a binary.
/// </remarks>
public sealed record ServiceRegistration
{
    /// <summary>The derived name (CR-34 consequence 2).</summary>
    public required ServiceName Name { get; init; }

    /// <summary>What the Services applet shows. The declaration's own words.</summary>
    public required string DisplayName { get; init; }

    public required ServiceStartType StartType { get; init; }

    public required ServiceAccount Account { get; init; }

    /// <summary>The tool the host launches, absolute and inside the installed root.</summary>
    public required string Executable { get; init; }

    /// <summary>Its arguments, one element each. Never a command line.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>
    /// The environment variables the host starts the tool with, name to value.
    /// </summary>
    /// <remarks>
    /// CR-42, and not a registration discriminator. The elevated helper writes these into the
    /// service image path as a closed host option, beside <c>--child</c> and
    /// <c>--working-directory</c>, and the host applies them to the child before start. There
    /// is still exactly one registration mechanism — this is one more piece of the same data
    /// every registration already carries, the way <see cref="Arguments"/> is. Empty is the
    /// common case.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The directory the tool is started in.</summary>
    /// <remarks>
    /// Carried explicitly because a Windows service inherits the system directory as its
    /// working directory, and every tool that resolves a relative path out of its own
    /// configuration would resolve it there.
    /// </remarks>
    public required string WorkingDirectory { get; init; }

    /// <summary>
    /// Whether it is a command as typed in a terminal and not a server (CR-78). All it says is kept, and
    /// it is started again when it ends after it has worked.
    /// </summary>
    public bool IsCommand { get; init; }

    /// <summary>For a command: the folders its programs are looked for in, before the user's own.</summary>
    public IReadOnlyList<string> SearchFirst { get; init; } = [];
}
