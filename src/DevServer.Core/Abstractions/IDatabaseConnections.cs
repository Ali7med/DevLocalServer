using System.Text;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>How the user wants database servers to be signed in to, and the servers the user added (CR-109).</summary>
public interface IDatabaseConnections
{
    /// <summary>Every one that was saved, in the order they were made.</summary>
    IReadOnlyList<DatabaseConnection> Current { get; }

    /// <summary>Keeps one, in place of the one it was made from. The password is only readable for this user of Windows.</summary>
    Task<OperationResult> SaveAsync(DatabaseConnection connection, CancellationToken cancellationToken = default);

    /// <summary>Forgets one. An installed server is signed in to as after its installation again.</summary>
    Task<OperationResult> RemoveAsync(DatabaseConnection connection, CancellationToken cancellationToken = default);
}

/// <summary>One saved connection: another way to sign in to an installed server, or a server the user added.</summary>
public sealed record DatabaseConnection
{
    /// <summary>What kind of server it is.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>
    /// For an added one a word of its own that stays, whatever its name is changed to: its backups are found by it. For an
    /// installed one where it keeps its databases, which is the same for the next version of it.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>Whether the user added it. Such a server is not started, stopped or set up from here.</summary>
    public bool IsAdded { get; init; }

    /// <summary>What the user calls an added one.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Where an added one is.</summary>
    public string Host { get; init; } = string.Empty;

    /// <summary>Zero for one that is found by a name of its own on that computer.</summary>
    public int Port { get; init; }

    /// <summary>
    /// A folder that this computer and the server can both open, for a server that writes its backups itself. Empty when
    /// it is on this computer.
    /// </summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>Who signs in. Empty where Windows says who it is.</summary>
    public string User { get; init; } = string.Empty;

    public string Password { get; init; } = string.Empty;

    /// <summary>Whether everything on the way is encrypted, for a kind of server that does not find that out by itself.</summary>
    public bool IsEncrypted { get; init; }

    /// <summary>Whether the automatic backups are made of it.</summary>
    public bool BacksUp { get; init; } = true;

    /// <summary>Whether this and another are kept in the same place.</summary>
    public bool IsSame(DatabaseConnection other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return IsAdded == other.IsAdded && PackageId == other.PackageId && string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Without the password, which would otherwise be in every text this is written into.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(PackageId.Value).Append(' ').Append(Id);
        return true;
    }
}

/// <summary>A kind of server a connection can be added for.</summary>
/// <param name="Port">Where such a server usually is.</param>
/// <param name="User">Who usually signs in to one, or empty when Windows says who it is.</param>
public sealed record DatabaseKind(PackageId PackageId, string Name, int Port, string User)
{
    /// <summary>Whether the programs that speak to it are on this computer.</summary>
    public bool IsInstalled { get; init; } = true;

    /// <summary>
    /// Whether it is of the kind that somebody else installs (CR-107): it writes its backups itself, can be found by a name
    /// on its computer, and takes the user of Windows.
    /// </summary>
    public bool IsOutside { get; init; }

    /// <summary>What brings its programs when that is something else than the server itself, or empty.</summary>
    public string Programs { get; init; } = string.Empty;

    /// <summary>The Package with that, or null for the server itself.</summary>
    public PackageId? Needs { get; init; }

    /// <summary>Whether the user has to say that the way there is encrypted.</summary>
    public bool OffersEncryption { get; init; }
}

/// <summary>Whether anything answers at an address.</summary>
public interface IAddressProbe
{
    /// <summary>Waits for a few seconds and no longer.</summary>
    Task<bool> AnswersAsync(string host, int port, CancellationToken cancellationToken = default);
}
