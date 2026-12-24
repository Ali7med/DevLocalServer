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

    /// <summary>What a kind of Project is, in one line, or empty.</summary>
    public static string KindDescription(ProjectType type)
    {
        var key = "ProjectKind_" + string.Concat(type.Value.Split('-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
        var text = Strings.Get(key);

        return string.Equals(text, key, StringComparison.Ordinal) ? string.Empty : text;
    }
}
