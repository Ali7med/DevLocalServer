using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DevServer.Core.Domain;

/// <summary>
/// The name a controllable service is registered with, derived and never declared.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-34 consequence 2.</b> A declaration states what a service is, not what it is
/// called. Two consequences follow, and both are the reason the derivation lives here
/// rather than in the declaration format: two declarations cannot collide on one name,
/// because the name is a function of an identifier this catalog already keeps unique; and
/// an entry left behind by a failed removal is identifiable as ours <em>by inspection</em>
/// — <see cref="Prefix"/> is visible in the Services applet next to every other service on
/// the machine, and <see cref="IsDerived"/> is the same question asked in code.
/// </para>
/// <para>
/// <b>The version is part of the name.</b> A <c>Managed</c> Package keeps many versions
/// installed at once (`17` §3.1), each in its own root, and each is separately
/// controllable — so a name keyed on the Package alone would have the second registration
/// silently take over the first one's entry and point the Service Control Manager at a
/// root the user did not choose.
/// </para>
/// <para>
/// It lives in the domain vocabulary and belongs to no module (`14` §6.14 rule 3a). The
/// installing workflow derives it to register, the removing workflow derives it to
/// deregister, and the Service Manager derives it to control — three callers, one rule.
/// Two rules would drift, and the drift would strand exactly the entry CR-3(a) exists to
/// prevent.
/// </para>
/// </remarks>
public readonly record struct ServiceName
{
    /// <summary>
    /// What every service this application registers is called first.
    /// </summary>
    /// <remarks>
    /// An underscore rather than a hyphen or a dot: the Service Control Manager accepts
    /// all three, and an underscore is the one that cannot be confused with the hyphens a
    /// <see cref="PackageId"/> and a version number both contain, so the boundary between
    /// the prefix and what follows it stays readable.
    /// </remarks>
    public const string Prefix = "DevServer_";

    /// <summary>What the Service Control Manager will not accept in a name.</summary>
    /// <remarks>
    /// Windows rejects a service name containing a path separator and truncates beyond 256
    /// characters. Both are the operating system's rules rather than this application's,
    /// which is why the derivation below neutralizes them instead of validating against a
    /// set of its own invention.
    /// </remarks>
    private const int MaximumLength = 256;

    private ServiceName(string value) => Value = value;

    /// <summary>The name as the Service Control Manager holds it.</summary>
    public string Value { get; }

    /// <summary>The name of a command that runs with a Project (CR-78).</summary>
    public static ServiceName ForProject(ProjectId projectId, string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        return new ServiceName($"{Prefix}project_{projectId.Value}_{id}");
    }

    /// <summary>
    /// The name one installed version's service is registered under.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Total rather than fallible, and deliberately so: every input it needs is already
    /// validated — a <see cref="PackageId"/> is letters, digits, hyphens and dots by
    /// construction, and the version is neutralized here. A derivation that could fail
    /// would give a removal a reason not to deregister, which is the one outcome CR-3(a)
    /// names.
    /// </para>
    /// <para>
    /// The version is neutralized rather than rejected because a version string is vendor
    /// text: <c>11.4.4</c>, <c>2.47.1-64-bit</c>, <c>v20.11.0</c>. Anything outside letters
    /// and digits becomes a single hyphen, so two versions cannot map to one name unless
    /// they were already indistinguishable.
    /// </para>
    /// </remarks>
    public static ServiceName Derive(PackageId packageId, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        var neutralized = new char[version.Length];

        for (var index = 0; index < version.Length; index++)
        {
            var character = version[index];

            neutralized[index] = character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'
                ? character
                : '-';
        }

        var derived = string.Create(
            CultureInfo.InvariantCulture,
            $"{Prefix}{packageId.Value}_{new string(neutralized)}");

        return new ServiceName(
            derived.Length <= MaximumLength ? derived : derived[..MaximumLength]);
    }

    /// <summary>Whether a name the machine already holds is one of ours.</summary>
    /// <remarks>
    /// The inspection half of CR-34 consequence 2, and the guard the elevated helper
    /// applies before it touches the Service Control Manager at all: a verb that would
    /// deregister <em>any</em> service is a verb that can be pointed at something this
    /// application never installed.
    /// </remarks>
    public static bool IsDerived([NotNullWhen(true)] string? candidate) =>
        candidate is not null &&
        candidate.Length > Prefix.Length &&
        candidate.StartsWith(Prefix, StringComparison.Ordinal);

    public override string ToString() => Value;
}
