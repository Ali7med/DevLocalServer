using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DevServer.Core.Domain;

/// <summary>
/// A package version that orders correctly.
/// </summary>
/// <remarks>
/// <para>
/// String comparison is the wrong answer and the tempting one: it puts "8.3.14" before
/// "8.3.9" and "11.4.4" before "8.2.0". Version selection, range checks and "is an
/// update available" all depend on ordering, so getting it wrong is not cosmetic — it
/// offers the user a downgrade and calls it an update.
/// </para>
/// <para>
/// Numeric segments compare numerically; anything after them compares ordinally and
/// sorts <em>before</em> the release it qualifies, so 1.0.0-beta precedes 1.0.0. That
/// is the convention every tool this application manages already uses.
/// </para>
/// </remarks>
public readonly record struct PackageVersion : IComparable<PackageVersion>
{
    private PackageVersion(string original, int[] numbers, string suffix)
    {
        Value = original;
        _numbers = numbers;
        _suffix = suffix;
    }

    private readonly int[] _numbers;
    private readonly string _suffix;

    /// <summary>The version exactly as declared. Never reformatted.</summary>
    /// <remarks>
    /// Preserved rather than normalized because it names a directory and appears in the
    /// installation record: rewriting "8.3" as "8.3.0" would produce a record that no
    /// longer matches the path it describes.
    /// </remarks>
    public string Value { get; }

    public static bool TryParse(string? candidate, [NotNullWhen(true)] out PackageVersion? version)
    {
        version = null;

        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        var separator = candidate.IndexOfAny(['-', '+']);
        var head = separator < 0 ? candidate : candidate[..separator];
        var suffix = separator < 0 ? string.Empty : candidate[(separator + 1)..];

        var parts = head.Split('.');
        var numbers = new int[parts.Length];

        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        version = new PackageVersion(candidate, numbers, suffix);
        return true;
    }

    public int CompareTo(PackageVersion other)
    {
        var length = Math.Max(_numbers.Length, other._numbers.Length);

        for (var i = 0; i < length; i++)
        {
            // A missing segment is zero, so 8.3 and 8.3.0 are the same version. Treating
            // them as different would make a range check reject the version it names.
            var mine = i < _numbers.Length ? _numbers[i] : 0;
            var theirs = i < other._numbers.Length ? other._numbers[i] : 0;

            if (mine != theirs)
            {
                return mine.CompareTo(theirs);
            }
        }

        return (_suffix.Length, other._suffix.Length) switch
        {
            (0, 0) => 0,
            (0, _) => 1,   // a release outranks its own pre-release
            (_, 0) => -1,
            _ => string.CompareOrdinal(_suffix, other._suffix),
        };
    }

    /// <summary>
    /// Whether a declared version falls inside an inclusive range, either bound optional.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Here, in L3, rather than inside the module that first needed it, because two callers
    /// now ask it of two different sets: the Package Manager asks it of what the machine has
    /// installed (`03`), and the Environment Manager asks it of what an Environment supplies
    /// (CR-15). CR-15's whole claim is that those are <em>one</em> rule. A second copy would
    /// drift the first time one side learned about a bound the other did not, and a Project
    /// would then be reported compatible with an Environment whose Package the installed
    /// check would have rejected — the two answers disagreeing about the same version.
    /// </para>
    /// <para>
    /// A version that cannot be parsed satisfies nothing. It should be unreachable — the
    /// declaration validator rejects it — but treating an uncomparable value as inside the
    /// range would be the permissive answer to a question nobody can answer, and the caller
    /// could not tell it apart from a genuine match.
    /// </para>
    /// <para>
    /// An unparseable <em>bound</em> fails the same way, and for the sharper reason: a range
    /// whose limit means nothing cannot exclude anything, so admitting the version would let
    /// a malformed declaration widen a range instead of failing it.
    /// </para>
    /// </remarks>
    public static bool Satisfies(string? candidate, string? minimum, string? maximum)
    {
        if (!TryParse(candidate, out var version))
        {
            return false;
        }

        if (minimum is not null &&
            (!TryParse(minimum, out var lowest) || version.Value < lowest.Value))
        {
            return false;
        }

        if (maximum is not null &&
            (!TryParse(maximum, out var highest) || version.Value > highest.Value))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// The release line a version belongs to: its leading numbers, such as "8.5" of "8.5.9".
    /// </summary>
    public static string LineOf(string version, int numbers)
    {
        ArgumentNullException.ThrowIfNull(version);

        return string.Join('.', version.Split('.').Take(numbers));
    }

    public static bool operator <(PackageVersion left, PackageVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(PackageVersion left, PackageVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(PackageVersion left, PackageVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(PackageVersion left, PackageVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => Value;
}
