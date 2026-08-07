using DevServer.App.Resources;
using DevServer.Core.Modules.EnvironmentManager;

namespace DevServer.App.Presentation;

/// <summary>Turns the Environment Manager's vocabulary into text a user can read.</summary>
/// <remarks>
/// The same boundary <see cref="ServiceText"/> occupies (`14` §17.3 rule 5): an
/// <see cref="EnvironmentStatus"/> is a code, and the wording is chosen here.
/// </remarks>
internal static class EnvironmentText
{
    public static string Status(EnvironmentStatus status)
    {
        var key = "EnvironmentStatus_" + status;
        var text = Strings.Get(key);

        return string.Equals(text, key, StringComparison.Ordinal)
            ? Strings.Get("Problem_Unknown")
            : text;
    }
}
