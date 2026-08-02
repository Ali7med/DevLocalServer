using System.Diagnostics.CodeAnalysis;

namespace DevServer.Core.Domain;

/// <summary>
/// The stable identifier of a Project (`04`, Project Identity).
/// </summary>
/// <remarks>
/// <para>
/// `04` requires every Project to carry a Unique Identifier <em>and</em> a Name, and both
/// are text. A wrapper rather than a bare string because swapping the two compiles, and the
/// swap stays invisible until a Project is resolved by a name the user has since changed —
/// which `04` explicitly permits them to do, since the name is theirs and the identifier is
/// what the stored row, the configuration file and every later reference point at.
/// </para>
/// <para>
/// The constrained character set is not cosmetic, and it matters more here than for
/// <see cref="PackageId"/>. This value <b>is</b> a file name: per-Project configuration is
/// one JSON file per Project keyed by this identifier (CR-5), so a value that could
/// traverse a path would let one Project's configuration be written on top of another's —
/// or outside the application's configuration directory entirely. Refusing it at the
/// boundary is what makes that impossible rather than merely checked in one place.
/// </para>
/// <para>
/// <b>Tighter than <see cref="PackageId"/>: no <c>.</c> at all</b>, exactly as
/// <see cref="EnvironmentId"/> is tighter and for the same reason. A Package identifier has
/// to admit dots because vendors' own identifiers carry them, and pays for that by
/// rejecting a leading or trailing dot to keep <c>..</c> out. A Project identifier is
/// <em>minted by this application</em> (<see cref="New"/>) and never authored by anyone, so
/// a dot buys nothing — and without it <c>..</c> is not expressible at all, which is a
/// stronger guarantee than a rule that has to be checked correctly every time.
/// </para>
/// <para>
/// Lower case only, for <see cref="PackageId"/>'s reason: a file system that compares
/// case-insensitively would treat two identifiers this type calls different as one name,
/// and the collision would surface only on the day one of them was written to disk — which,
/// for this identifier, is the day the Project is registered.
/// </para>
/// </remarks>
public readonly record struct ProjectId
{
    /// <summary>The longest identifier this type accepts.</summary>
    /// <remarks>
    /// The same bound <see cref="PackageId"/> and <see cref="EnvironmentId"/> use. A value
    /// the store would truncate is refused here instead: a truncated identifier is a
    /// different Project, and the configuration file named after the original would then be
    /// read by it.
    /// </remarks>
    private const int MaximumLength = 64;

    private ProjectId(string value) => Value = value;

    /// <summary>The identifier's text.</summary>
    public string Value { get; }

    /// <summary>Mints a new identifier.</summary>
    /// <remarks>
    /// <para>
    /// Generated rather than derived from the name or from the location. `04` fixes neither
    /// as unique — two Projects may share a name, and nothing in `04` forbids registering
    /// the same directory twice — so a derived identifier would either collide or force
    /// this application to refuse something the specification permits.
    /// </para>
    /// <para>
    /// <c>"N"</c> is 32 lower-case hexadecimal digits, so every value this produces is one
    /// <see cref="TryCreate"/> accepts. That holds by construction rather than by a check
    /// here: a factory that could emit a value its own validator rejects would fail at the
    /// store, long after the call that produced it — and the Project the user just
    /// registered would be the one that vanished.
    /// </para>
    /// </remarks>
    public static ProjectId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>Creates an identifier, or reports that the candidate is not one.</summary>
    public static bool TryCreate(string? candidate, [NotNullWhen(true)] out ProjectId? id)
    {
        id = null;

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

        id = new ProjectId(candidate);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}
