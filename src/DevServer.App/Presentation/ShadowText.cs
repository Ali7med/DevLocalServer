using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.Presentation;

/// <summary>
/// Turns the search path's answer to CR-32 into the sentence the user reads.
/// </summary>
/// <remarks>
/// <para>
/// The same boundary <see cref="ProblemText"/>, <see cref="PackageText"/> and
/// <see cref="ServiceText"/> occupy (`14` §17.3 rule 5). A <see cref="ShadowedCommand"/>
/// is a reported fact — a command name, the directory that answers it first, and whether
/// that directory is in the machine block — and the wording is chosen here.
/// </para>
/// <para>
/// <b>Here rather than on a screen, because two screens now ask.</b> The Packages screen
/// asks about the installation the user has selected; the overview asks about every
/// installed Package at once. The same fact worded twice is two chances for one of them to
/// tell a user with a machine-wide copy that they can fix it themselves — which is the one
/// thing this sentence exists to get right, since a machine-wide winner is precisely the
/// case this application cannot outrank without elevation.
/// </para>
/// <para>
/// Null is the ordinary case and reads as nothing. Saying "nothing shadows this" beside
/// every installation would put an explanation on screen for the situation that needs
/// none.
/// </para>
/// </remarks>
internal static class ShadowText
{
    /// <summary>What the shell will run instead, or nothing when it will not.</summary>
    /// <remarks>
    /// The two cases are worded apart. A machine-wide winner is one this application cannot
    /// get ahead of at all; a user-scope one is an entry the developer put there themselves
    /// and can reorder. Telling them the same thing for both gives the wrong instruction in
    /// one of the two.
    /// </remarks>
    public static string Describe(ShadowedCommand? shadow) => shadow switch
    {
        null => string.Empty,
        { IsMachineWide: true } => Strings.Format(
            "Packages_Shadowed_Machine", shadow.Command, shadow.ResolvedFrom),
        _ => Strings.Format("Packages_Shadowed_User", shadow.Command, shadow.ResolvedFrom),
    };
}
