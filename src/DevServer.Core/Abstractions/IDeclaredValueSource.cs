using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Projects, out of a declaration, the values one operation requires a caller to supply.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-29(b)'s remaining half.</b> Every plan request carries
/// <see cref="InstallPlanRequest.SuppliedValues"/>, and until this contract existed nothing
/// told a caller <em>which</em> values to put in it. A Package whose declaration substitutes
/// a value the caller never supplied was planned, approved, started, and only then refused
/// during step resolution — so the user consented to an operation that could not have
/// succeeded, which is the one thing consent is supposed to rule out (`14` §12.5, C23).
/// </para>
/// <para>
/// The fact comes from the declaration, so it is established here rather than by the
/// caller: only the Package Definition layer may read one (Rule 3, `14` §5.6). This is the
/// fourth instance of the arrangement <see cref="IPackageIndexSource"/>,
/// <see cref="IServiceEndpointSource"/> and <see cref="IDeclaredRequirementSource"/>
/// already establish — L2 projects a declaration into a neutral shape, and the format
/// never crosses the seam.
/// </para>
/// <para>
/// A projection over the catalog already in memory. Synchronous and performing no IO, for
/// the reason <see cref="IStepPlanResolver"/> gives: an asynchronous signature would
/// advertise work §5.6 forbids this layer to do.
/// </para>
/// <para>
/// <b>Not asked per version, and that is a property of the format rather than an
/// omission.</b> `17` §3.5 declares operations per Package; a
/// <see cref="Domain.PackageVersion"/> carries a location and an integrity reference and
/// no steps of its own. So the answer cannot vary by version, and a version parameter
/// here would be one no realization could read — which is worse than its absence, because
/// a caller would reasonably believe it was consulted.
/// </para>
/// </remarks>
public interface IDeclaredValueSource
{
    /// <summary>What one operation of one Package needs supplied before it can be run.</summary>
    /// <remarks>
    /// Reported rather than defaulted. A planner that invented a value would write a
    /// guessed port into a configuration file and produce a service bound somewhere the
    /// developer never chose and would not recognize (`05`, CR-13) — the refusal this
    /// contract makes possible costs a question; the guess costs a machine nobody can
    /// explain.
    /// </remarks>
    OperationResult<DeclaredValues> Required(PackageId packageId, PackageOperation operation);

    /// <summary>What kind of setting one of a Package's values is, and where its address is shown.</summary>
    /// <remarks>
    /// Always answered. What the declaration does not say, or no longer says because the catalog has
    /// moved on, is told from the name as it was before a declaration could say it.
    /// </remarks>
    DeclaredSetting Setting(PackageId packageId, string name);

    /// <summary>The names of the values that nobody else may see. Empty for a Package that is not in the catalog.</summary>
    IReadOnlyList<string> Secrets(PackageId packageId);
}

/// <summary>What a value is, which decides how it is checked and what is offered beside it.</summary>
public enum DeclaredValueKind
{
    Text,

    /// <summary>A port on this computer. No two installations may have the same.</summary>
    Port,

    Folder,

    /// <summary>A host and a port.</summary>
    Address,

    /// <summary>A list of names, changed with switches instead of being typed (CR-62).</summary>
    Modules,
}

/// <summary>What a declaration says about one value.</summary>
/// <param name="Place">
/// Which of the Package's addresses this port is, when it is one the user needs besides the main one: a stable
/// word, whose text the presentation boundary chooses. Null for any other.
/// </param>
public sealed record DeclaredSetting(DeclaredValueKind Kind, string? Place = null);

/// <summary>Everything one operation needs a caller to decide.</summary>
/// <remarks>
/// Two shapes rather than one list, because the two are supplied through two different
/// members of a plan request and only one of them is the user's to type.
/// <see cref="Values"/> are settings that travel in
/// <see cref="InstallPlanRequest.SuppliedValues"/>;
/// <see cref="RequiresDataDirectory"/> is answered by
/// <see cref="InstallPlanRequest.DataDirectory"/>, which is a location this application
/// derives (CR-29b) rather than a value a developer states. Collapsing them would have a
/// caller offering the user a text box for a path the Version Manager already owns.
/// </remarks>
public sealed record DeclaredValues
{
    /// <summary>The values the caller must supply, in the order the declaration uses them.</summary>
    /// <remarks>
    /// Empty for most Packages, and empty is an answer rather than a failure: a Package
    /// that expands an archive and renders nothing configurable needs nothing decided.
    /// </remarks>
    public required IReadOnlyList<DeclaredValue> Values { get; init; }

    /// <summary>
    /// Whether this operation writes somewhere outside the versioned root that the caller
    /// must name.
    /// </summary>
    /// <remarks>
    /// True only for a Package that hosts data the installation does not own — a database
    /// server's directory, which CR-14 rule 2 keeps outside the root so removal cannot take
    /// the user's work with it. False for every Package that only expands into its own
    /// root, and a caller that supplied a location anyway would put a path on the
    /// installation record that nothing ever created.
    /// </remarks>
    public required bool RequiresDataDirectory { get; init; }

    /// <summary>
    /// The names of <see cref="Values"/> that <paramref name="supplied"/> does not answer
    /// and no default covers.
    /// </summary>
    /// <remarks>
    /// The one rule that decides whether an operation may proceed, stated once so the
    /// planner that refuses and the screen that disables its own button cannot disagree
    /// about it. Two copies would eventually offer the user a button that plans into a
    /// refusal, which is the failure this whole contract exists to remove.
    /// </remarks>
    public IReadOnlyList<string> Missing(IReadOnlyDictionary<string, string> supplied)
    {
        ArgumentNullException.ThrowIfNull(supplied);

        // Blank counts as absent. A text box the user cleared is not a decision, and
        // substituting an empty port into a configuration file produces a file the tool
        // rejects at first start with a message pointing nowhere near this application.
        return
        [
            .. Values
                .Where(value => !value.HasDefault)
                .Where(value => !supplied.TryGetValue(value.Name, out var text) || string.IsNullOrWhiteSpace(text))
                .Select(value => value.Name),
        ];
    }

    /// <summary>
    /// What this operation will actually substitute: the declared defaults with
    /// <paramref name="supplied"/> laid over them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The user's value always wins, and a default is only ever reached for a value they
    /// did not state. That ordering is what makes a default a suggestion rather than a
    /// policy — the developer's port replaces the declaration's, and nothing here can put
    /// the declaration's back.
    /// </para>
    /// <para>
    /// Filtered to the names this operation actually uses, which is load-bearing for
    /// CR-25: an update decides what to carry forward by comparing the user's stored values
    /// against the keys the new version declares, so a key list holding values no
    /// declaration substitutes would carry dead settings forward for ever.
    /// </para>
    /// </remarks>
    public IReadOnlyDictionary<string, string> Resolve(IReadOnlyDictionary<string, string> supplied)
    {
        ArgumentNullException.ThrowIfNull(supplied);

        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var value in Values)
        {
            if (supplied.TryGetValue(value.Name, out var stated) && !string.IsNullOrWhiteSpace(stated))
            {
                resolved[value.Name] = stated;
            }
            else if (value.DefaultValue is { } declared)
            {
                resolved[value.Name] = declared;
            }
        }

        return resolved;
    }
}

/// <summary>One value an operation substitutes and a caller has to decide.</summary>
public sealed record DeclaredValue
{
    /// <summary>
    /// The name the declaration substitutes under, and the key a plan request carries it
    /// as.
    /// </summary>
    /// <remarks>
    /// A stable code, never a sentence. `14` §17.3 rule 5 keeps wording out of every layer
    /// below the presentation boundary, so a name reaches the user as whatever that
    /// boundary chooses to call it — which is what lets the same value be labelled in
    /// Arabic and in English without either layer knowing about the other.
    /// </remarks>
    public required string Name { get; init; }

    /// <summary>What kind of value it is, and where its address is shown.</summary>
    public required DeclaredSetting Setting { get; init; }

    /// <summary>The value the declaration suggests, or null when it suggests none.</summary>
    /// <remarks>
    /// <para>
    /// Null is the honest answer for anything the shipped content cannot responsibly
    /// choose, and it is what makes the value <em>required</em>: a caller that supplies
    /// nothing for it is refused before approval instead of failing during resolution.
    /// </para>
    /// <para>
    /// A default is never applied silently by a screen that does not show it. It is
    /// offered, the user sees it before they approve anything, and they may replace it —
    /// which is the difference between a suggestion and a value nobody chose.
    /// </para>
    /// </remarks>
    public string? DefaultValue { get; init; }

    /// <summary>Whether the declaration suggests a value for this one.</summary>
    public bool HasDefault => DefaultValue is not null;
}
