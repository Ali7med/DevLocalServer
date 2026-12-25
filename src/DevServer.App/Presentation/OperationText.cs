using System.Globalization;
using DevServer.App.Resources;
using DevServer.Core.Results;

namespace DevServer.App.Presentation;

/// <summary>
/// Turns a finished <see cref="OperationResult"/> into the one line a screen shows about it.
/// </summary>
/// <remarks>
/// <para>
/// <b>It exists for the partial outcome, which <see cref="ProblemText"/> cannot describe.</b>
/// A problem says what went wrong; it does not say that four of six services are now running
/// and two are not. CR-46(b) makes that outcome ordinary rather than exceptional — a failure is
/// contained, not rolled back — so a screen that reported only the first problem would leave
/// the user believing an activation did nothing when most of it took effect.
/// </para>
/// <para>
/// <b>Package identifiers are named, and that is deliberate.</b> `17` §3.1 keeps identifiers
/// out of prose about a Package, but this is not prose about a Package: it is the list of which
/// ones the user must now attend to, and "two did not start" without saying which two is an
/// answer nobody can act on. The Environments screen already shows the same identifiers in
/// what an Environment supplies.
/// </para>
/// </remarks>
internal static class OperationText
{
    /// <summary>Describes a result that did not simply succeed.</summary>
    /// <param name="result">The finished operation.</param>
    /// <param name="fallback">What to say when the result carries no problem to describe.</param>
    /// <param name="known">The reason, where more is known about it than the problem says. Or null.</param>
    public static string Describe(OperationResult result, string fallback, string? known = null)
    {
        ArgumentNullException.ThrowIfNull(result);

        var reason = known ?? (result.Problems.Count > 0
            ? ProblemText.Describe(result.Problems[0])
            : fallback);

        return result.IsPartial
            ? string.Format(
                CultureInfo.CurrentCulture,
                Strings.Operation_Partial,
                string.Join(", ", result.IncompleteSteps),
                reason)
            : reason;
    }
}
