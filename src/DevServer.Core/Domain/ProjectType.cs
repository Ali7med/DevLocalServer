using System.Diagnostics.CodeAnalysis;

namespace DevServer.Core.Domain;

/// <summary>
/// The kind of Project, as an opaque identifier (`04`, Supported Project Types).
/// </summary>
/// <remarks>
/// <para>
/// <b>A value, not an enumeration, and that is Rule 3 rather than a preference.</b> `04`
/// gives examples of supported types — a framework, a language, a runtime, a site of static
/// files — and every one of them is a specific development tool. An enumeration listing them
/// would put those names in <c>DevServer.Core</c>, which is the one thing Rule 3 forbids and
/// which <c>ArchitectureTests.Core_names_no_specific_development_tool</c> fails the build
/// over. The check is right: per-tool branching is how that rule dies, and a closed
/// enumeration is the first branch.
/// </para>
/// <para>
/// <b>The Package side already solved this exact problem.</b> A Package's identity is
/// <see cref="PackageId"/> — an opaque value — and everything tool-specific lives in the
/// shipped declarations, interpreted by <c>DevServer.Packages</c>; the Core never learns the
/// word for any of them. A Project's type is the same shape of thing and takes the same
/// answer, which also gives `14` §2.2 its consequence: <b>supporting another kind of Project
/// becomes a data addition rather than a Core change and a recompile.</b>
/// </para>
/// <para>
/// <b>What this costs, stated plainly.</b> The Core can no longer tell a supported type from
/// a typo — <c>laravel</c> and <c>larvael</c> are equally valid values here. That check
/// belongs to whatever holds the catalog of supported types, and <b>no document in this
/// repository defines that catalog or where it lives</b> (see
/// <see cref="Modules.ProjectManager.IProjectOperations.IdentifyTypeAsync"/>, which refuses
/// automatic identification for the neighbouring reason). Until it is defined, this type
/// guarantees exactly what it can: that the value is well formed, storable, and safe to put
/// in a path or a report. Guaranteeing more would mean inventing the list.
/// </para>
/// <para>
/// The character set matches <see cref="EnvironmentId"/>'s rather than
/// <see cref="PackageId"/>'s: no dot, because a type identifier is a short word this
/// application writes into rows and reports, and without dots <c>..</c> is not expressible
/// at all. Lower case only, so a store that compares case-insensitively cannot hold two
/// values this type calls different.
/// </para>
/// </remarks>
public readonly record struct ProjectType
{
    /// <summary>The longest identifier this type accepts.</summary>
    /// <remarks>
    /// The same bound the other identifiers use. A value the store would truncate is refused
    /// here instead: a truncated type is a different type, and every Project carrying it
    /// would silently change kind.
    /// </remarks>
    private const int MaximumLength = 64;

    private ProjectType(string value) => Value = value;

    /// <summary>The identifier's text. Never shown to the user as it stands.</summary>
    /// <remarks>
    /// A key, not a label. The presentation layer maps it to wording in the user's language,
    /// as it does for every other stable code (`14` §17.3 rule 5) — which is also what keeps
    /// a type's <em>name</em> translatable while its identity stays fixed.
    /// </remarks>
    public string Value { get; }

    /// <summary>Creates a type identifier, or reports that the candidate is not one.</summary>
    /// <remarks>
    /// Well-formedness only. Whether the value names a type this application supports is a
    /// question this type deliberately cannot answer — see the remarks above.
    /// </remarks>
    public static bool TryCreate(string? candidate, [NotNullWhen(true)] out ProjectType? type)
    {
        type = null;

        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > MaximumLength)
        {
            return false;
        }

        foreach (var character in candidate)
        {
            var permitted = character is >= 'a' and <= 'z'
                or >= '0' and <= '9'
                or '-';

            if (!permitted)
            {
                return false;
            }
        }

        // A leading or trailing hyphen produces a value that is awkward as a file name and,
        // on Windows, is where an argument stops being an argument and starts being a
        // switch.
        if (candidate[0] == '-' || candidate[^1] == '-')
        {
            return false;
        }

        type = new ProjectType(candidate);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}
