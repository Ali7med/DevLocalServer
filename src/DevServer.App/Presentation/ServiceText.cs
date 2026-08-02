using DevServer.App.Resources;
using DevServer.Core.Domain;

namespace DevServer.App.Presentation;

/// <summary>
/// Turns the Service Manager's vocabulary into text a user can read.
/// </summary>
/// <remarks>
/// <para>
/// The same boundary <see cref="ProblemText"/> and <see cref="PackageText"/> occupy
/// (`14` §17.3 rule 5). A <see cref="ServiceRunState"/> and a
/// <see cref="ServiceStartType"/> are codes; the wording is chosen here, so the same
/// reported value reads in Arabic or in English without either layer knowing about the
/// other.
/// </para>
/// <para>
/// Keyed on the enum member name rather than a <c>switch</c>, for the reason
/// <see cref="PackageText"/> gives: a switch has a default arm whose honest content is text
/// for a value this file has not been taught, and keying on the name makes a new member
/// surface as its own missing key instead of borrowing a neighbour's sentence.
/// </para>
/// </remarks>
internal static class ServiceText
{
    /// <summary>What the service is doing, as the Service Control Manager reports it.</summary>
    public static string State(ServiceRunState state) => Resolve("ServiceState_", state);

    /// <summary>
    /// When Windows will start it, in the user's terms rather than the platform's.
    /// </summary>
    /// <remarks>
    /// Worded as an answer to "when does this start" rather than as the platform's own
    /// three words. "Automatic" tells a developer nothing about whether closing this
    /// application will stop their database; "at every boot" tells them exactly why it will
    /// not (CR-4 revision 2).
    /// </remarks>
    public static string StartType(ServiceStartType? startType) =>
        startType is { } value ? Resolve("ServiceStartType_", value) : string.Empty;

    private static string Resolve<TValue>(string prefix, TValue value)
        where TValue : struct, Enum
    {
        var key = prefix + value;
        var text = Strings.Get(key);

        return string.Equals(text, key, StringComparison.Ordinal)
            ? Strings.Get("Problem_Unknown")
            : text;
    }
}
