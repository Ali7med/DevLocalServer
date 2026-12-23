using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Projects the controllable service one installed version exposes, out of its declaration.
/// </summary>
/// <remarks>
/// <para>
/// The same arrangement as <see cref="IServiceEndpointSource"/> and
/// <see cref="IDeclaredValueSource"/>: the Package Definition layer reads the declaration
/// and hands the Core a neutral shape. Without it, the two callers that need registration
/// facts — the installing workflow and the Service Manager — would have to read a
/// declaration, which is the one thing Rule 3 removes from every layer but L2.
/// </para>
/// <para>
/// <b>It does not answer what the service is called.</b> The name is derived by the
/// application from identity and version (<see cref="ServiceName"/>, CR-34 consequence 2),
/// so a declaration cannot state one, cannot collide with another declaration's, and cannot
/// leave behind an entry nobody can attribute.
/// </para>
/// <para>
/// A projection over data it is handed. The configuration values arrive as an argument and
/// nothing here performs IO (`14` §5.6).
/// </para>
/// </remarks>
public interface IDeclaredServiceSource
{
    /// <summary>
    /// The service this installed version exposes, or nothing.
    /// </summary>
    /// <remarks>
    /// Null for a Package that declares no service — every Command Line Tool and every
    /// Development Tool in the shipped catalog — and null is an answer rather than a
    /// failure. Null is also the answer when the definition cannot be resolved, for the
    /// reason a removal has to keep working on a damaged installation: refusing to describe
    /// a service is not a reason to refuse the operation that was going to take it away.
    /// </remarks>
    DeclaredService? Service(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> configurationValues);
}

/// <summary>One controllable service, as its declaration describes it for this installation.</summary>
public sealed record DeclaredService
{
    /// <summary>What the Services applet will show.</summary>
    /// <remarks>
    /// The declaration's own text, and untranslated by design. It names the tool in the
    /// operating system's own list, beside services from every other vendor on the machine;
    /// a name that changed with this application's language setting would be a name the user
    /// could not search for twice.
    /// </remarks>
    public required string DisplayName { get; init; }

    public required ServiceStartType StartType { get; init; }

    public required ServiceAccount Account { get; init; }

    /// <summary>The tool to run, absolute and inside the installed root.</summary>
    public required string Executable { get; init; }

    /// <summary>Its arguments, one element each, every placeholder already substituted.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>
    /// The environment variables the tool is started with, name to value.
    /// </summary>
    /// <remarks>
    /// CR-42. Data the declaration carried and this layer projected, never anything this layer
    /// understands. It reaches the running process only through the service image path the
    /// registration writes and the host reads — so a tool configured by an environment
    /// variable is expressible without any layer above L1 learning what the variable means, or
    /// even that there is one. Empty for every service in the catalog but the one that needs it.
    /// </remarks>
    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>The port readiness is observed on, when the declaration names one.</summary>
    /// <remarks>
    /// A started process is not a ready service. Carried so the Service Manager can wait for
    /// the tool to accept a connection before it reports Running — without it, a Project
    /// would be told its database is up while the server is still opening its files.
    /// </remarks>
    public int? ReadinessPort { get; init; }

    /// <summary>The folder it is started in, or null for the installed root (CR-81).</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>How long readiness may take before the start counts as unproven.</summary>
    public required TimeSpan ReadinessTimeout { get; init; }
}
