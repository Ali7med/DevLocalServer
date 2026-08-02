using System.Diagnostics.CodeAnalysis;

namespace DevServer.Core.Domain;

/// <summary>
/// The stable identifier of a Development Environment (`05`).
/// </summary>
/// <remarks>
/// <para>
/// A wrapper rather than a bare string, for the reason <see cref="PackageId"/> gives and
/// one this concept adds. An Environment carries an identifier and a user-given name, both
/// strings; swapping them compiles, and the swap is invisible until a Project resolves its
/// Environment by a name the user has since changed. The name is the user's to rename and
/// to translate; the identifier is what a Project's stored reference points at (CR-24
/// makes that reference run Project → Environment and only that way), so it must survive
/// both.
/// </para>
/// <para>
/// The constrained character set is not cosmetic. This value is written into the
/// operational store, appears in a <see cref="Results.Problem"/>'s detail, and is the kind
/// of value that later becomes part of a path — an export folder, a log file per
/// Environment. Rejecting a traversable value at the boundary is what makes those uses
/// safe by construction rather than each defended separately.
/// </para>
/// <para>
/// <b>Tighter than <see cref="PackageId"/>: no <c>.</c> at all</b>, the way
/// <see cref="Abstractions.RestorePointId"/> is tighter for the same reason. A Package
/// identifier has to admit dots because vendors' own identifiers carry them, and it pays
/// for that by rejecting a leading or trailing dot to keep <c>..</c> out. An Environment
/// identifier is <em>minted by this application</em> (<see cref="New"/>) and never
/// authored by anyone, so a dot buys nothing — and without it <c>..</c> is not expressible
/// at all, which is a stronger guarantee than a rule that has to be checked correctly.
/// </para>
/// <para>
/// Lower case only, for <see cref="PackageId"/>'s reason: a file system that compares
/// case-insensitively would treat two identifiers this type calls different as one name,
/// and the collision would appear only on the day someone writes the identifier to disk.
/// </para>
/// </remarks>
public readonly record struct EnvironmentId
{
    /// <summary>The longest identifier this type accepts.</summary>
    /// <remarks>
    /// The same bound <see cref="PackageId"/> uses. A value the store would truncate is
    /// refused here instead: a truncated identifier is a different Environment, and the
    /// Project pointing at the original would silently resolve to it.
    /// </remarks>
    private const int MaximumLength = 64;

    private EnvironmentId(string value) => Value = value;

    /// <summary>The identifier's text.</summary>
    public string Value { get; }

    /// <summary>Mints a new identifier.</summary>
    /// <remarks>
    /// <para>
    /// The identity is generated rather than derived from the name, because `05` lets the
    /// user call two Environments the same thing and this application has no business
    /// refusing that. A name-derived identifier would make the second one either collide
    /// or be renamed by the application.
    /// </para>
    /// <para>
    /// <c>"N"</c> is 32 lower-case hexadecimal digits, so every value this produces is one
    /// <see cref="TryCreate"/> accepts. That is asserted by construction rather than
    /// checked here: a factory that could emit a value its own validator rejects would
    /// fail at the store, long after the call that produced it.
    /// </para>
    /// </remarks>
    public static EnvironmentId New() => new(Guid.NewGuid().ToString("N"));

    /// <summary>Creates an identifier, or reports why the candidate is not one.</summary>
    public static bool TryCreate(string? candidate, [NotNullWhen(true)] out EnvironmentId? id)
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

        // A leading or trailing hyphen produces a value that is awkward as a directory
        // name and, on Windows, is where an argument stops being an argument and starts
        // being a switch.
        if (candidate[0] == '-' || candidate[^1] == '-')
        {
            return false;
        }

        id = new EnvironmentId(candidate);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}
