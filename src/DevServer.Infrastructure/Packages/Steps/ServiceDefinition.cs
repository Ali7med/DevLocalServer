namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// A controllable process as a <c>defineService</c> step described it.
/// </summary>
/// <remarks>
/// <para>
/// A description, not a running thing. Nothing in this record has been started, and — since
/// CR-3 — nothing in it has been registered either.
/// </para>
/// <para>
/// <b>The restraint outlived the reason first given for it, and is stronger now.</b> It was
/// written because the Service Manager did not exist. It does now, and a step still records
/// rather than acts, because starting or registering here would be this layer deciding
/// <em>when a service runs</em> and <em>when the machine is changed</em> — decisions
/// belonging to a workflow (§5.7). Registration in particular is an act of the operation
/// (CR-3(b)), performed after the declared steps and through the elevated helper: a step that
/// raised a consent prompt would interrupt an operation the user had already approved, with a
/// restore point held open behind it.
/// </para>
/// <para>
/// The failure this prevents is concrete: a database left running after an install the user
/// never asked to start, outliving the operation that spawned it, with no component aware it
/// exists.
/// </para>
/// </remarks>
internal sealed record ServiceDefinition
{
    /// <summary>The label of the step that declared it, for reporting.</summary>
    public required string Label { get; init; }

    /// <summary>The absolute path of the process to start, inside the package's root.</summary>
    public required string Executable { get; init; }

    /// <summary>Its arguments, one element each. Never a command line.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>The environment variables the process would be started with, name to value.</summary>
    /// <remarks>
    /// CR-42. Carried, not interpreted — the same restraint as every other field here. A
    /// definition that dropped it would leave the workflow that registers unable to reach the
    /// tool the one variable that decides whether it recycles itself out of existence on a
    /// working day. Empty for every service in the catalog but the one that needs it.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The directory the process would start in.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>What the Services applet would show, when the declaration states one.</summary>
    public string? DisplayName { get; init; }

    /// <summary>When Windows would start it, as declared.</summary>
    /// <remarks>
    /// Text rather than an enumeration, for the same reason <see cref="ReadinessKind"/> is:
    /// this executor carries what the resolver emitted and interprets none of it. Turning it
    /// into a typed value here would be this layer deciding what a declared word means, which
    /// is the Package Definition layer's job and nobody else's (`14` §5.6).
    /// </remarks>
    public string? StartType { get; init; }

    /// <summary>Which built-in account it would run as, as declared.</summary>
    public string? Account { get; init; }

    /// <summary>
    /// How readiness is observed: <c>processAlive</c> or <c>port</c>.
    /// </summary>
    /// <remarks>
    /// Carried through rather than interpreted. A started process is not a ready service,
    /// and the component that will act on this distinction is the one Phase 3 adds;
    /// discarding it here would leave that component with no way to tell a server that is
    /// serving from one that is still opening its files.
    /// </remarks>
    public required string ReadinessKind { get; init; }

    /// <summary>The port to observe, when the kind is <c>port</c>.</summary>
    public string? ReadinessPort { get; init; }

    /// <summary>How long readiness may take before the service counts as failed.</summary>
    public required TimeSpan ReadinessTimeout { get; init; }
}
