using System.Diagnostics.CodeAnalysis;

namespace DevServer.Core.Domain;

/// <summary>
/// The stable identifier of a Package.
/// </summary>
/// <remarks>
/// <para>
/// A wrapper rather than a bare string, because an identifier and a display name are
/// both strings and swapping them compiles. The identifier is never shown to the user:
/// it is what the installation record refers to and what a declaration is keyed by, so
/// it must survive translation and renaming.
/// </para>
/// <para>
/// The constrained character set is not cosmetic. An identifier becomes part of a
/// directory name under the install root, so anything that could traverse a path or
/// collide when a file system compares case-insensitively is rejected at the boundary
/// rather than defended against at every use.
/// </para>
/// </remarks>
public readonly record struct PackageId
{
    private PackageId(string value) => Value = value;

    public string Value { get; }

    /// <summary>Creates an identifier, or reports why the candidate is not one.</summary>
    public static bool TryCreate(string? candidate, [NotNullWhen(true)] out PackageId? id)
    {
        id = null;

        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > 64)
        {
            return false;
        }

        foreach (var character in candidate)
        {
            var permitted = character is >= 'a' and <= 'z'
                or >= '0' and <= '9'
                or '-' or '.';

            if (!permitted)
            {
                return false;
            }
        }

        // A leading or trailing separator produces a directory name that is awkward at
        // best and, for '.', means something specific to the file system.
        if (candidate[0] is '-' or '.' || candidate[^1] is '-' or '.')
        {
            return false;
        }

        id = new PackageId(candidate);
        return true;
    }

    public override string ToString() => Value;
}
