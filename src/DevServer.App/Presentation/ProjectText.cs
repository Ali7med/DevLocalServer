using DevServer.App.Resources;
using DevServer.Core.Domain;

namespace DevServer.App.Presentation;

/// <summary>Turns the Project Manager's vocabulary into text a user can read.</summary>
/// <remarks>The same boundary <see cref="ServiceText"/> occupies (`14` §17.3 rule 5).</remarks>
internal static class ProjectText
{
    public static string Status(ProjectStatus status)
    {
        var key = "ProjectStatus_" + status;
        var text = Strings.Get(key);

        return string.Equals(text, key, StringComparison.Ordinal)
            ? Strings.Get("Problem_Unknown")
            : text;
    }
}
