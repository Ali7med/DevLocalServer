using System.Text;

namespace DevServer.Core.Domain;

/// <summary>The local name a Project answers to: <c>{name}.localhost</c> (CR-50).</summary>
public static class SiteHost
{
    private const string Suffix = ".localhost";

    /// <summary>Reserved for testing: nobody on the internet can own a name under it (CR-70).</summary>
    private const string ShortSuffix = ".test";

    /// <summary>The longest label a host name may have.</summary>
    private const int MaximumLabel = 63;

    private const int IdentityLength = 6;

    /// <summary>
    /// A name for every Project, all different. The Project's own name gives it, then its
    /// folder's, because a name in another script leaves nothing a host name may contain.
    /// Whoever registered first keeps a shared name, and the next one gets part of its identity.
    /// A reserved name belongs to something other than a Project and is never given to one.
    /// </summary>
    public static IReadOnlyDictionary<ProjectId, string> Assign(
        IEnumerable<Project> projects,
        IEnumerable<string>? reserved = null)
    {
        ArgumentNullException.ThrowIfNull(projects);

        var hosts = new Dictionary<ProjectId, string>();
        var taken = new HashSet<string>(reserved ?? [], StringComparer.Ordinal);

        foreach (var project in projects
            .OrderBy(project => project.RegisteredAt)
            .ThenBy(project => project.Id.Value, StringComparer.Ordinal))
        {
            var identity = project.Id.Value[..Math.Min(IdentityLength, project.Id.Value.Length)].Trim('-');
            var label = Label(project.Name) ?? Label(FolderOf(project.Location)) ?? $"site-{identity}";

            if (!taken.Add(label))
            {
                label = $"{label[..Math.Min(label.Length, MaximumLabel - IdentityLength - 1)].TrimEnd('-')}-{identity}";

                // Two identities that start alike. The whole identity cannot be shared.
                if (!taken.Add(label))
                {
                    label = $"site-{project.Id.Value}"[..Math.Min(MaximumLabel, project.Id.Value.Length + 5)].TrimEnd('-');
                    taken.Add(label);
                }
            }

            hosts[project.Id] = label + Suffix;
        }

        return hosts;
    }

    /// <summary>The shorter name of the same site.</summary>
    public static string Short(string host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return host[..^Suffix.Length] + ShortSuffix;
    }

    private static string? Label(string name)
    {
        var label = new StringBuilder();

        foreach (var character in name)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                label.Append(char.ToLowerInvariant(character));
            }
            else if (label.Length > 0 && label[^1] != '-')
            {
                label.Append('-');
            }

            if (label.Length == MaximumLabel)
            {
                break;
            }
        }

        var trimmed = label.ToString().Trim('-');

        return trimmed.Length > 0 ? trimmed : null;
    }

    private static string FolderOf(string location) =>
        location.TrimEnd('\\', '/').Split('\\', '/')[^1];
}
