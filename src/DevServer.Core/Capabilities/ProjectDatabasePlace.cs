using System.Diagnostics.CodeAnalysis;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Core.Capabilities;

/// <summary>Tells from a Project's settings which database it uses, and whether that is one of DevServer's.</summary>
public static class ProjectDatabasePlace
{
    /// <summary>
    /// The database on one of these servers that the settings lead to, or null when they lead elsewhere: to another
    /// computer, port or user, or to none.
    /// </summary>
    public static ProjectDatabase? On(ProjectSettingsFile file, IReadOnlyDictionary<string, string> said, IEnumerable<DatabaseServer> servers)
    {
        foreach (var server in servers)
        {
            foreach (var part in file.With.Where(part => part.Packages.Contains(server.PackageId)))
            {
                if (NameIn(part, said, server) is { } name && part.Values.All(value => IsAccountOf(server, value.Value, said.GetValueOrDefault(value.Key))))
                {
                    return new ProjectDatabase(server.PackageId, server.Version, name);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The database on this server that the settings lead to, whichever account they use, or null when they lead elsewhere
    /// or to none. <see cref="On"/> answers the same for the account of DevServer's own.
    /// </summary>
    public static string? NameOn(ProjectSettingsFile file, IReadOnlyDictionary<string, string> said, DatabaseServer server) => file.With
        .Where(part => part.Packages.Contains(server.PackageId))
        .Select(part => NameIn(part, said, server))
        .FirstOrDefault(name => name is not null);

    /// <summary>The servers of which the settings want one, or null when they want none.</summary>
    public static PackageSettings? Wanted(ProjectSettingsFile file, IReadOnlyDictionary<string, string> said) =>
        file.With.Where(part => part.Values.Values.Any(NamesDatabase)).FirstOrDefault(part =>
        {
            // What tells one kind of server from another is written out, as in DB_CONNECTION=mysql.
            var telling = part.Values.Where(value => value.Value.Length > 0 && !value.Value.Contains('{') && !IsHere(value.Value)).ToList();

            return telling.Count > 0
                ? telling.All(value => IsSaid(part, value.Key, value.Value, said))
                : NameIn(part, said) is not null;
        });

    /// <summary>
    /// The port on this computer where the settings expect such a server, as DevServer's are: without a password.
    /// Null when they lead to another computer or name a password.
    /// </summary>
    public static int? PortHere(PackageSettings part, IReadOnlyDictionary<string, string> said)
    {
        var port = part.UsualPort;

        foreach (var (name, template) in part.Values)
        {
            var text = said.GetValueOrDefault(name) ?? string.Empty;

            if (text.Length == 0)
            {
                continue;
            }

            if (template is "" or "{password}" || (IsHere(template) && !IsHere(text)))
            {
                return null;
            }

            if (template.Contains("{port}", StringComparison.Ordinal))
            {
                if (SettingsTemplate.PortHere(template, text) is { } own)
                {
                    port = own;
                }
                else if (part.UsualPort is not { } usual || !SettingsTemplate.LeadsTo(template, text, usual, usual))
                {
                    return null;
                }
            }
        }

        return port;
    }

    private static string? NameIn(PackageSettings part, IReadOnlyDictionary<string, string> said) => part.Values
        .Where(value => NamesDatabase(value.Value))
        .Select(value => said.TryGetValue(value.Key, out var text) ? SettingsTemplate.DatabaseIn(value.Value, text) : null)
        .FirstOrDefault(name => name is not null && DatabaseName.IsUsable(name));

    private static string? NameIn(PackageSettings part, IReadOnlyDictionary<string, string> said, DatabaseServer server) =>
        NameIn(part, said) is { } name && !server.Declared.Own.Contains(name, StringComparer.OrdinalIgnoreCase) &&
        part.Values.All(value => LeadsTo(part, value.Key, value.Value, said, server))
            ? name
            : null;

    /// <summary>Whether a value is no other account than the one DevServer itself uses: without a password, or with the one the user gave.</summary>
    private static bool IsAccountOf(DatabaseServer server, string template, string? text) => template switch
    {
        "" => string.IsNullOrEmpty(text),
        "{password}" => (text ?? string.Empty) == (server.Connection?.Password ?? string.Empty),
        "{user}" => (text ?? string.Empty) == server.Declared.User,
        _ => true,
    };

    private static bool LeadsTo(PackageSettings part, string name, string template, IReadOnlyDictionary<string, string> said, DatabaseServer server)
    {
        var text = said.GetValueOrDefault(name) ?? string.Empty;

        return template switch
        {
            // Who opens it does not change which one it is.
            "" or "{user}" or "{password}" => true,

            // Where nothing is said, this computer is meant.
            _ when IsHere(template) && !said.ContainsKey(name) => true,
            // One that is not reached at a port has a name of its own (CR-107), and the same words can name one elsewhere.
            _ when template.StartsWith(ServerPlaceholder, StringComparison.Ordinal) => server.Declared.Address is { } address && IsServer(text, address),
            _ when template.Contains("{port}", StringComparison.Ordinal) => text.Length == 0
                ? part.UsualPort == server.Declared.Port
                : SettingsTemplate.LeadsTo(template, text, server.Declared.Port, part.UsualPort),
            _ when template.Contains('{') => true,
            _ => IsSaid(part, name, template, said),
        };
    }

    private const string ServerPlaceholder = $"{{{ServiceSubjectFactory.ServerValue}}}";

    /// <summary>The ways to write "this computer" before the name of a server, and what may follow it.</summary>
    private static bool IsServer(string text, string address)
    {
        var said = text.Split(';')[0].Trim().Split('\\', 2);
        var own = address.Split('\\', 2);

        return said[0].ToLowerInvariant() is "." or "(local)" or "localhost" or "127.0.0.1" &&
            string.Equals(said.ElementAtOrDefault(1) ?? string.Empty, own.ElementAtOrDefault(1) ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSaid(PackageSettings part, string name, string wanted, IReadOnlyDictionary<string, string> said) =>
        said.TryGetValue(name, out var text) &&
        (text == wanted || (IsHere(wanted) && IsHere(text)) || (part.Same.TryGetValue(name, out var other) && text == other));

    /// <summary>The settings that say who opens the database, or where it is.</summary>
    public static IReadOnlyList<string> NamesOf(ProjectSettingsFile file, IReadOnlyDictionary<string, string> said, bool login) =>
        (Wanted(file, said) ?? file.With.FirstOrDefault(part => part.Values.Values.Any(NamesDatabase))) is not { } part ? [] :
        [
            .. part.Values
                .Where(value => login
                    ? value.Value is "" or "{user}" or "{password}" || value.Value.Contains("{login}", StringComparison.Ordinal) || value.Value.Contains("{user}", StringComparison.Ordinal)
                    : IsHere(value.Value) || value.Value.Contains("{port}", StringComparison.Ordinal))
                .Select(value => value.Key),
        ];

    private static bool IsHere([NotNullWhen(true)] string? host) => host is not null && SettingsTemplate.IsHere(host);

    private static bool NamesDatabase(string template) => template.Contains(DeclaredDatabaseServer.DatabasePlaceholder, StringComparison.Ordinal);
}
