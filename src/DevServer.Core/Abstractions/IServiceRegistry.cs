using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Remembers how a service is started, and starts and stops it.
/// </summary>
/// <remarks>
/// <para>
/// A service is a program of the signed-in user (CR-49), and no member of this asks for
/// administrator rights.
/// </para>
/// <para>
/// <b>An outward capability, not a module.</b> It belongs to no module and every module may
/// depend on it (`14` §6.13, §6.14 rule 3). That is what makes CR-3(a) buildable at all:
/// removal has to deregister, removal is the Package Manager's, and `02` draws no edge from
/// the Package Manager to the Service Manager. A capability both may use is the shape the
/// architecture already has for the search path, and inventing an edge would have been the
/// erosion the conformance suite exists to catch.
/// </para>
/// </remarks>
public interface IServiceRegistry
{
    /// <summary>What the machine currently holds under this name.</summary>
    /// <remarks>
    /// Asked before deregistering, and before offering a control, so a screen does not offer to
    /// start something that is not there.
    /// </remarks>
    ServiceRegistryEntry Query(ServiceName name);

    /// <summary>
    /// Writes down how one installed version is started, in place of an entry that is already there.
    /// </summary>
    /// <remarks>
    /// CR-34: every controllable service in this catalog is started by <em>one</em> image
    /// plus arguments, so there is no per-tool registration path and no <c>kind</c> anywhere
    /// to select one. What varies between two Packages is data — the executable the host
    /// launches, its arguments and the display name.
    /// </remarks>
    Task<OperationResult> RegisterAsync(ServiceRegistration registration, CancellationToken cancellationToken = default);

    /// <summary>Forgets how the service is started. Refused while it runs.</summary>
    /// <remarks>
    /// <b>Absent is success.</b> The requested state is the state that holds, and a removal
    /// that reported a failure because the entry had already gone would invite a second
    /// removal of a Package that is no longer there.
    /// </remarks>
    Task<OperationResult> DeregisterAsync(ServiceName name, CancellationToken cancellationToken = default);

    /// <summary>Starts the service.</summary>
    /// <remarks>
    /// Returns when its program runs or has refused to — not
    /// when the tool inside the host is serving. Readiness is a separate observation and it
    /// belongs to the caller, because only the caller knows what the tool declared as
    /// evidence of being ready.
    /// </remarks>
    Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default);

    /// <summary>Stops the service.</summary>
    /// <remarks>
    /// It is asked to end and has time to write what it holds (`14` §15.4). Succeeds when the program
    /// and everything it started are gone, and a service that has not stopped within the bound is
    /// reported.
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

    /// <summary>
    /// Whether it does not run because it was asked to stop: here, by an operation that needed its files, or by
    /// the program AI tools start. Also when nothing has started it since it was registered. Otherwise one that
    /// was started has ended by itself.
    /// </summary>
    public bool WasAskedToStop { get; init; }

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

/// <summary>How one service is started.</summary>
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
    /// CR-42, and not a registration discriminator. They are a closed option of the host, beside
    /// <c>--child</c> and <c>--working-directory</c>, which applies them to the child before start. There
    /// is still exactly one registration mechanism — this is one more piece of the same data
    /// every registration already carries, the way <see cref="Arguments"/> is. Empty is the
    /// common case.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The directory the tool is started in.</summary>
    /// <remarks>
    /// Carried explicitly, because every tool that resolves a relative path out of its own
    /// configuration does so from here.
    /// </remarks>
    public required string WorkingDirectory { get; init; }

    /// <summary>
    /// Whether it is a command as typed in a terminal and not a server (CR-78). All it says is kept, and
    /// it is started again when it ends after it has worked.
    /// </summary>
    public bool IsCommand { get; init; }

    /// <summary>For a command: the folders its programs are looked for in, before the user's own.</summary>
    public IReadOnlyList<string> SearchFirst { get; init; } = [];

    /// <summary>For a command: folders that are not searched even when they are on the user's search path.</summary>
    public IReadOnlyList<string> SearchNot { get; init; } = [];
}
